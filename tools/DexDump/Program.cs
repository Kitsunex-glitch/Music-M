using System;
using System.Collections.Generic;
using System.IO;

namespace DexDump
{
    // Минимальный парсер DEX + дизассемблер Dalvik (только чтение, без пересборки).
    //
    // Режимы:
    //   DexDump <dex> <classDescriptor> [methodName]   — дамп класса/метода
    //   DexDump -x <dex> <methodRefSubstring>           — найти все методы, вызывающие указанный метод (xref)
    internal static class Program
    {
        private static int Main(string[] args)
        {
            if (args.Length >= 3 && args[0] == "-x")
                return FindCallers(args[1], args[2]);

            if (args.Length >= 3 && args[0] == "-s")
                return FindStringUsers(args[1], args[2]);

            if (args.Length < 2)
            {
                Console.WriteLine("Usage: DexDump <dex-file> <class-descriptor> [methodName]");
                Console.WriteLine("       DexDump -x <dex-file> <methodRefSubstring>");
                Console.WriteLine("Example: DexDump classes.dex Laug; a");
                Console.WriteLine("Example: DexDump -x classes.dex Laug;->a(");
                return 1;
            }

            var dexPath = args[0];
            var classDesc = args[1];
            var methodFilter = args.Length > 2 ? args[2] : null;

            var dex = new DexFile(File.ReadAllBytes(dexPath));

            var found = false;
            foreach (var cd in dex.ClassDefs)
            {
                if (dex.GetTypeName(cd.ClassIdx) != classDesc)
                    continue;

                found = true;
                Console.WriteLine($"=== Class {classDesc} (source: {dex.GetString(cd.SourceFileIdx)}) ===");
                Console.WriteLine($"superclass: {dex.GetTypeName(cd.SuperclassIdx)}");
                Console.WriteLine($"interfaces: {string.Join(", ", cd.Interfaces.ConvertAll(i => dex.GetTypeName(i)))}");
                Console.WriteLine();

                foreach (var m in dex.GetMethods(cd))
                {
                    if (methodFilter != null && m.Name != methodFilter)
                        continue;

                    Console.WriteLine($"--- method {m.Name}{m.ProtoShort} (access 0x{m.AccessFlags:x}) ---");
                    var code = dex.GetCode(cd, m);
                    if (code == null)
                        Console.WriteLine("  <no code>");
                    else
                        Disassembler.Disassemble(dex, code, Console.Out);
                    Console.WriteLine();
                }
            }

            if (!found)
            {
                Console.WriteLine("Class not found: " + classDesc);
                return 2;
            }
            return 0;
        }

        // Находит все method_id, чьё "Class->name(proto)" содержит подстроку,
        // затем ищет invoke-* инструкции с этими индексами во всех методах.
        private static int FindCallers(string dexPath, string methodRefSubstring)
        {
            var dex = new DexFile(File.ReadAllBytes(dexPath));

            var targets = new HashSet<uint>();
            for (uint i = 0; i < dex.MethodIdsSize; i++)
            {
                string refStr;
                try { refStr = dex.GetMethodRef(i); } catch { continue; }
                if (refStr != null && refStr.Contains(methodRefSubstring, StringComparison.Ordinal))
                {
                    targets.Add(i);
                    Console.WriteLine($"TARGET methodId=0x{i:x} {refStr}");
                }
            }

            if (targets.Count == 0)
            {
                Console.WriteLine("No matching method refs for: " + methodRefSubstring);
                return 3;
            }

            Console.WriteLine();

            foreach (var cd in dex.ClassDefs)
            {
                foreach (var m in dex.GetMethods(cd))
                {
                    var code = dex.GetCode(cd, m);
                    if (code == null) continue;

                    var hits = new List<string>();
                    var insns = code.Insns;
                    int pc = 0;
                    while (pc < insns.Length)
                    {
                        ushort u = insns[pc];
                        byte op = (byte)(u & 0xFF);
                        int len = InstructionLength(op);

                        if (len >= 2 && pc + 1 < insns.Length)
                        {
                            // format 35c: invoke-virtual/super/direct/static/interface {vC..vG}, meth@BBBB
                            // format 3rc: invoke-kind/range {vCCCC..vNNNN}, meth@BBBB
                            bool isInvoke = (op >= 0x6e && op <= 0x72) || (op >= 0x74 && op <= 0x78) || op == 0x73;
                            if (isInvoke)
                            {
                                ushort idx = insns[pc + 1];
                                if (targets.Contains(idx))
                                {
                                    string kind = (op == 0x73 || (op >= 0x74 && op <= 0x78)) ? "3rc" : "35c";
                                    hits.Add($"  @{pc:x4} op=0x{op:x2}({kind}) meth=0x{idx:x} {dex.GetMethodRef(idx)}");
                                }
                            }
                        }

                        pc += len;
                    }

                    if (hits.Count > 0)
                    {
                        Console.WriteLine($"CALLER {dex.GetTypeName(cd.ClassIdx)}->{m.Name}{m.ProtoShort} (regs={code.RegistersSize}, ins={code.InsSize})");
                        foreach (var h in hits) Console.WriteLine(h);
                        Console.WriteLine();
                    }
                }
            }

            return 0;
        }

        // Находит методы, которые грузят строку (const-string), содержащую подстроку.
        private static int FindStringUsers(string dexPath, string needle)
        {
            var dex = new DexFile(File.ReadAllBytes(dexPath));

            foreach (var cd in dex.ClassDefs)
            {
                foreach (var m in dex.GetMethods(cd))
                {
                    var code = dex.GetCode(cd, m);
                    if (code == null) continue;

                    var insns = code.Insns;
                    int pc = 0;
                    var hits = new List<string>();
                    while (pc < insns.Length)
                    {
                        ushort u = insns[pc];
                        byte op = (byte)(u & 0xFF);
                        int len = InstructionLength(op);
                        if ((op == 0x1a || op == 0x1c) && pc + 1 < insns.Length)
                        {
                            uint sidx = insns[pc + 1];
                            string s = null;
                            try { s = dex.GetString(sidx); } catch { }
                            if (s != null && s.Contains(needle, StringComparison.Ordinal))
                                hits.Add($"  @{pc:x4} {(op == 0x1a ? "const-string" : "const-class")} \"{s}\"");
                        }
                        pc += len;
                    }

                    if (hits.Count > 0)
                    {
                        Console.WriteLine($"USER {dex.GetTypeName(cd.ClassIdx)}->{m.Name}{m.ProtoShort}");
                        foreach (var h in hits) Console.WriteLine(h);
                        Console.WriteLine();
                    }
                }
            }
            return 0;
        }

        // Длина Dalvik-инструкции в code units (16-bit) по opcode.
        private static int InstructionLength(byte op)
        {
            if (op == 0x00 || op == 0x01 || op == 0x04 || op == 0x07) return 1;          // 10x
            if (op >= 0x02 && op <= 0x03) return 1;                                        // 12x
            if (op >= 0x05 && op <= 0x06) return 1;                                        // 12x
            if (op >= 0x08 && op <= 0x09) return 1;                                        // 12x
            if (op >= 0x0a && op <= 0x0d) return 1;                                        // 11x
            if (op >= 0x0e && op <= 0x11) return 1;                                        // 10x
            if (op == 0x12) return 1;                                                      // 11n
            if (op >= 0x13 && op <= 0x16) return 2;                                        // 21s/21h
            if (op >= 0x17 && op <= 0x18) return 2;                                        // 21s/31i (const-wide)
            if (op == 0x18) return 5;                                                      // const-wide (51l)
            if (op == 0x19) return 1;                                                      // 11x
            if (op == 0x1a || op == 0x1b) return 2;                                        // 21c
            if (op == 0x1c) return 2;                                                      // 21c
            if (op == 0x1d) return 1;                                                      // 11x
            if (op == 0x1e || op == 0x1f) return 1;                                        // 11x/10x
            if (op == 0x20) return 2;                                                      // 22x
            if (op == 0x21) return 1;                                                      // 12x
            if (op == 0x22) return 2;                                                      // 22c
            if (op == 0x23) return 2;                                                      // 22c
            if (op == 0x24 || op == 0x25) return 3;                                        // 35c/3rc fill-array
            if (op == 0x26) return 3;                                                      // 31t fill-array
            if (op == 0x27) return 1;                                                      // throw
            if (op == 0x28) return 1;                                                      // 10t
            if (op == 0x29) return 2;                                                      // 20t
            if (op == 0x2a) return 3;                                                      // 30t
            if (op >= 0x2b && op <= 0x2c) return 3;                                        // 31t/31c
            if (op >= 0x2d && op <= 0x31) return 2;                                        // 23x
            if (op >= 0x32 && op <= 0x37) return 2;                                        // 22t
            if (op >= 0x38 && op <= 0x3d) return 2;                                        // 21t
            if (op >= 0x3e && op <= 0x43) return 1;                                        // 10x
            if (op >= 0x44 && op <= 0x51) return 2;                                        // 23x
            if (op >= 0x52 && op <= 0x5f) return 2;                                        // 22c
            if (op >= 0x60 && op <= 0x6d) return 2;                                        // 21c
            if (op >= 0x6e && op <= 0x72) return 3;                                        // 35c
            if (op == 0x73) return 3;                                                      // 3rc
            if (op >= 0x74 && op <= 0x78) return 3;                                        // 35c
            if (op == 0x79 || op == 0x7a) return 3;                                        // 3rc (0x79/0x7a)
            if (op >= 0x7b && op <= 0x8f) return 1;                                        // 12x
            if (op >= 0x90 && op <= 0xaf) return 2;                                        // 23x
            if (op >= 0xb0 && op <= 0xcf) return 1;                                        // 12x
            if (op >= 0xd0 && op <= 0xd7) return 2;                                        // 22s
            if (op >= 0xd8 && op <= 0xe2) return 2;                                        // 22b
            if (op >= 0xe3 && op <= 0xf9) return 1;                                        // 10x/20t/22c/32x (rare)
            if (op >= 0xfa && op <= 0xff) return 4;                                        // 45cc/4rcc/51l/invoke-polymorphic
            // payload-псевдоинструкции (nop с идентификатором в старшем байте) — обрабатываются
            // в Disassembler; здесь для xref достаточно длины 1, чтобы не зависнуть.
            return 1;
        }
    }
}
