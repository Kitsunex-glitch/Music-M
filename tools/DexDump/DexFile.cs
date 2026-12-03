using System;
using System.Collections.Generic;
using System.Text;

namespace DexDump
{
    public sealed class ClassDef
    {
        public uint ClassIdx;
        public uint AccessFlags;
        public uint SuperclassIdx;
        public uint InterfacesOff;
        public uint SourceFileIdx;
        public uint AnnotationsOff;
        public uint ClassDataOff;
        public uint StaticValuesOff;
        public List<uint> Interfaces = new();
    }

    public sealed class MethodInfo
    {
        public uint MethodIdx;
        public uint AccessFlags;
        public uint CodeOff;
        public string Name;
        public string ProtoShort;
    }

    public sealed class CodeItem
    {
        public ushort RegistersSize;
        public ushort InsSize;
        public ushort OutsSize;
        public ushort TriesSize;
        public uint InsnsSize;
        public ushort[] Insns; // code units (16-bit)
        public byte[] Raw;
        public uint DebugInfoOff;
    }

    public sealed class DexFile
    {
        public readonly byte[] Data;
        private uint _stringIdsOff, _typeIdsOff, _protoIdsOff, _fieldIdsOff, _methodIdsOff, _classDefsOff;
        private uint _stringIdsSize, _typeIdsSize, _protoIdsSize, _fieldIdsSize, _methodIdsSize, _classDefsSize;

        public uint MethodIdsSize => _methodIdsSize;

        public readonly List<ClassDef> ClassDefs = new();

        public DexFile(byte[] data)
        {
            Data = data;
            if (Encoding.ASCII.GetString(data, 0, 4) != "dex\n")
                throw new InvalidDataException("Not a DEX file");

            _stringIdsSize = U4(0x38); _stringIdsOff = U4(0x3C);
            _typeIdsSize = U4(0x40); _typeIdsOff = U4(0x44);
            _protoIdsSize = U4(0x48); _protoIdsOff = U4(0x4C);
            _fieldIdsSize = U4(0x50); _fieldIdsOff = U4(0x54);
            _methodIdsSize = U4(0x58); _methodIdsOff = U4(0x5C);
            _classDefsSize = U4(0x60); _classDefsOff = U4(0x64);

            for (uint i = 0; i < _classDefsSize; i++)
            {
                uint off = _classDefsOff + i * 32;
                var cd = new ClassDef
                {
                    ClassIdx = U4(off + 0),
                    AccessFlags = U4(off + 4),
                    SuperclassIdx = U4(off + 8),
                    InterfacesOff = U4(off + 12),
                    SourceFileIdx = U4(off + 16),
                    AnnotationsOff = U4(off + 20),
                    ClassDataOff = U4(off + 24),
                    StaticValuesOff = U4(off + 28)
                };
                if (cd.InterfacesOff != 0)
                {
                    uint sz = U4(cd.InterfacesOff);
                    for (uint k = 0; k < sz; k++)
                        cd.Interfaces.Add(U2(cd.InterfacesOff + 4 + k * 2));
                }
                ClassDefs.Add(cd);
            }
        }

        private ushort U2(uint off) => (ushort)(Data[off] | (Data[off + 1] << 8));
        private uint U4(uint off) => (uint)(Data[off] | (Data[off + 1] << 8) | (Data[off + 2] << 16) | (Data[off + 3] << 24));

        public string GetString(uint idx)
        {
            if (idx == 0xFFFFFFFF) return null;
            uint dataOff = U4(_stringIdsOff + idx * 4);
            return ReadMutf8(dataOff);
        }

        private string ReadMutf8(uint off)
        {
            // utf16_size (uleb128)
            ReadUleb(off, out _, out uint p);
            var sb = new StringBuilder();
            while (true)
            {
                int a = Data[p++];
                if (a == 0) break;
                if (a < 0x80) sb.Append((char)a);
                else if ((a & 0xE0) == 0xC0) { int b = Data[p++]; sb.Append((char)(((a & 0x1F) << 6) | (b & 0x3F))); }
                else if ((a & 0xF0) == 0xE0) { int b = Data[p++]; int c = Data[p++]; sb.Append((char)(((a & 0x0F) << 12) | ((b & 0x3F) << 6) | (c & 0x3F))); }
                else sb.Append((char)a);
            }
            return sb.ToString();
        }

        public uint ReadUleb(uint off, out uint size, out uint endOff)
        {
            uint result = 0; int shift = 0; uint pos = off; int bytes = 0;
            while (true)
            {
                byte b = Data[pos++]; bytes++;
                result |= (uint)(b & 0x7F) << shift;
                if ((b & 0x80) == 0) break;
                shift += 7;
            }
            size = (uint)bytes; endOff = pos;
            return result;
        }

        public string GetTypeName(uint typeIdx)
        {
            if (typeIdx == 0xFFFFFFFF) return null;
            uint strIdx = U4(_typeIdsOff + typeIdx * 4);
            return GetString(strIdx);
        }

        public string GetMethodName(uint methodIdx)
        {
            uint nameIdx = U4(_methodIdsOff + methodIdx * 8 + 4);
            return GetString(nameIdx);
        }

        public string GetMethodProto(uint methodIdx)
        {
            ushort protoIdx = U2(_methodIdsOff + methodIdx * 8 + 2);
            return ProtoShort(protoIdx);
        }

        private string ProtoShort(ushort protoIdx)
        {
            uint off = _protoIdsOff + (uint)protoIdx * 12;
            uint returnType = U4(off + 4);
            uint paramsOff = U4(off + 8);
            var sb = new StringBuilder("(");
            if (paramsOff != 0)
            {
                uint sz = U4(paramsOff);
                for (uint k = 0; k < sz; k++)
                    sb.Append(TypeDesc(U2(paramsOff + 4 + k * 2)));
            }
            sb.Append(')');
            sb.Append(TypeDesc(returnType));
            return sb.ToString();
        }

        public string TypeDesc(uint typeIdx) => GetTypeName(typeIdx) ?? "?";

        public string GetFieldRef(uint fieldIdx)
        {
            ushort classIdx = U2(_fieldIdsOff + fieldIdx * 8);
            ushort typeIdx = U2(_fieldIdsOff + fieldIdx * 8 + 2);
            uint nameIdx = U4(_fieldIdsOff + fieldIdx * 8 + 4);
            return $"{GetTypeName(classIdx)}->{GetString(nameIdx)}:{GetTypeName(typeIdx)}";
        }

        public string GetMethodRef(uint methodIdx)
        {
            ushort classIdx = U2(_methodIdsOff + methodIdx * 8);
            return $"{GetTypeName(classIdx)}->{GetMethodName(methodIdx)}{GetMethodProto(methodIdx)}";
        }

        public IEnumerable<MethodInfo> GetMethods(ClassDef cd)
        {
            if (cd.ClassDataOff == 0) yield break;

            uint p = cd.ClassDataOff;
            uint staticFields = ReadUleb(p, out _, out p);
            uint instanceFields = ReadUleb(p, out _, out p);
            uint directMethods = ReadUleb(p, out _, out p);
            uint virtualMethods = ReadUleb(p, out _, out p);

            SkipFields(staticFields, ref p);
            SkipFields(instanceFields, ref p);

            foreach (var m in ReadMethods(directMethods, ref p))
                yield return m;
            foreach (var m in ReadMethods(virtualMethods, ref p))
                yield return m;
        }

        private void SkipFields(uint count, ref uint p)
        {
            uint idx = 0;
            for (uint i = 0; i < count; i++)
            {
                uint diff = ReadUleb(p, out _, out p);
                idx += diff;
                ReadUleb(p, out _, out p); // access
            }
        }

        private List<MethodInfo> ReadMethods(uint count, ref uint p)
        {
            var list = new List<MethodInfo>();
            uint idx = 0;
            for (uint i = 0; i < count; i++)
            {
                uint diff = ReadUleb(p, out _, out p);
                idx += diff;
                uint access = ReadUleb(p, out _, out p);
                uint codeOff = ReadUleb(p, out _, out p);
                list.Add(new MethodInfo
                {
                    MethodIdx = idx,
                    AccessFlags = access,
                    CodeOff = codeOff,
                    Name = GetMethodName(idx),
                    ProtoShort = GetMethodProto(idx)
                });
            }
            return list;
        }

        public CodeItem GetCode(ClassDef cd, MethodInfo m)
        {
            if (m.CodeOff == 0) return null;
            uint off = m.CodeOff;
            var ci = new CodeItem
            {
                RegistersSize = U2(off + 0),
                InsSize = U2(off + 2),
                OutsSize = U2(off + 4),
                TriesSize = U2(off + 6),
                DebugInfoOff = U4(off + 8),
                InsnsSize = U4(off + 12)
            };
            ci.Insns = new ushort[ci.InsnsSize];
            for (uint i = 0; i < ci.InsnsSize; i++)
                ci.Insns[i] = U2(off + 16 + i * 2);
            return ci;
        }
    }
}
