/* RVIP: fast save format. Writes a whole object graph to a byte array and reads it back.
   BinaryFormatter spends most of its time on per-object bookkeeping, which takes seconds in
   the wasm interpreter. Here every type gets one small generated method that copies its
   fields, objects are numbered in the order they are met, and the file is
     magic | type table (names, field lists) | object table (type, size) | delegates | field data
   All objects are allocated before any field is filled, so cycles need no fix-ups. Hash based
   collections are filled last because their keys must be complete to be hashed.
   Field lists are stored: a save from a build with added or removed fields still loads. */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Text;

namespace RogueBasin
{
    static class RvipGraph
    {
        const int Magic = 0x32535254; // "TRS2"
        const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        public static bool IsGraph(byte[] data) => data.Length > 4 && BitConverter.ToInt32(data, 0) == Magic;

        enum Kind { Fields, RawArray, RefArray, StructArray, String, TypeName, Delegate, Collection }

        sealed class Codec
        {
            static readonly Dictionary<Type, Codec> cache = new Dictionary<Type, Codec>();
            public readonly Type Type, Element;
            public readonly Kind Kind;
            public readonly FieldInfo[] Fields = Array.Empty<FieldInfo>();
            public readonly Action<Writer, object> Write;
            public readonly Action<Reader, object> Read;
            public readonly CollectionCodec Collection;
            public readonly MethodInfo[] BeforeWrite, AfterWrite, AfterRead;

            public static Codec For(Type type)
            {
                if (!cache.TryGetValue(type, out var codec)) cache[type] = codec = new Codec(type);
                return codec;
            }

            Codec(Type type)
            {
                Type = type;
                if (type.IsPointer || type.IsByRefLike) throw new NotSupportedException("Cannot save " + type);
                if (type == typeof(string)) { Kind = Kind.String; return; }
                if (typeof(Type).IsAssignableFrom(type)) { Kind = Kind.TypeName; return; }
                if (typeof(Delegate).IsAssignableFrom(type)) { Kind = Kind.Delegate; return; }
                if (type.IsArray)
                {
                    Element = type.GetElementType();
                    Kind = !Element.IsValueType ? Kind.RefArray : IsScalar(Element) ? Kind.RawArray : Kind.StructArray;
                    if (Kind != Kind.StructArray) return;
                    if (type.GetArrayRank() != 1) throw new NotSupportedException("Cannot save " + type);
                    Fields = FieldsOf(Element);
                    Write = Generate<Action<Writer, object>>(typeof(Writer), WriteValue);
                    Read = Generate<Action<Reader, object>>(typeof(Reader), ReadValue);
                    return;
                }
                var collection = CollectionSurrogate.Base(type);
                if (collection != null)
                {
                    Kind = Kind.Collection;
                    var args = collection.GetGenericArguments();
                    Collection = (CollectionCodec)Activator.CreateInstance(args.Length == 2
                        ? typeof(MapCodec<,>).MakeGenericType(args) : typeof(SetCodec<>).MakeGenericType(args));
                    return;
                }
                Kind = Kind.Fields;
                Fields = IsScalar(type) ? Fields : FieldsOf(type);
                Write = Generate<Action<Writer, object>>(typeof(Writer), WriteValue);
                Read = Generate<Action<Reader, object>>(typeof(Reader), ReadValue);
                BeforeWrite = Callbacks<OnSerializingAttribute>();
                AfterWrite = Callbacks<OnSerializedAttribute>();
                AfterRead = Callbacks<OnDeserializedAttribute>();
            }

            MethodInfo[] Callbacks<T>() where T : Attribute
            {
                var found = Type.GetMethods(Instance).Where(m => m.IsDefined(typeof(T), false)).ToArray();
                return found.Length == 0 ? null : found;
            }

            static bool IsPointerSized(Type type) => type == typeof(IntPtr) || type == typeof(UIntPtr) || type.IsPointer;
            internal static bool IsScalar(Type type) => type.IsEnum || type.IsPrimitive && !IsPointerSized(type);

            static FieldInfo[] FieldsOf(Type type)
            {
                var fields = new List<FieldInfo>();
                for (var t = type; t != null && t != typeof(object) && t != typeof(ValueType); t = t.BaseType)
                    fields.AddRange(t.GetFields(Instance | BindingFlags.DeclaredOnly)
                        .Where(f => !f.IsNotSerialized && !IsPointerSized(f.FieldType)));
                return fields.ToArray();
            }

            // Both generated methods take (stream, object) and visit the object's fields, or every element of a struct array.
            T Generate<T>(Type stream, Action<ILGenerator, Type, Action> value) where T : Delegate
            {
                var method = new DynamicMethod("RvipGraph_" + Type.Name, typeof(void), new[] { stream, typeof(object) }, typeof(RvipGraph).Module, true);
                var il = method.GetILGenerator();
                if (Element != null)
                {
                    var index = il.DeclareLocal(typeof(int));
                    var item = il.DeclareLocal(Element.MakeByRefType());
                    Label next = il.DefineLabel(), test = il.DefineLabel();
                    il.Emit(OpCodes.Br, test);
                    il.MarkLabel(next);
                    il.Emit(OpCodes.Ldarg_1); il.Emit(OpCodes.Ldloc, index); il.Emit(OpCodes.Ldelema, Element); il.Emit(OpCodes.Stloc, item);
                    Visit(il, Element, () => il.Emit(OpCodes.Ldloc, item), value);
                    il.Emit(OpCodes.Ldloc, index); il.Emit(OpCodes.Ldc_I4_1); il.Emit(OpCodes.Add); il.Emit(OpCodes.Stloc, index);
                    il.MarkLabel(test);
                    il.Emit(OpCodes.Ldloc, index); il.Emit(OpCodes.Ldarg_1); il.Emit(OpCodes.Ldlen); il.Emit(OpCodes.Conv_I4);
                    il.Emit(OpCodes.Blt, next);
                }
                else if (Type.IsValueType) Visit(il, Type, () => { il.Emit(OpCodes.Ldarg_1); il.Emit(OpCodes.Unbox, Type); }, value);
                else foreach (var field in Fields)
                    Visit(il, field.FieldType, () => { il.Emit(OpCodes.Ldarg_1); il.Emit(OpCodes.Ldflda, field); }, value);
                il.Emit(OpCodes.Ret);
                return (T)method.CreateDelegate(typeof(T));
            }

            static void Visit(ILGenerator il, Type type, Action address, Action<ILGenerator, Type, Action> value)
            {
                if (!type.IsValueType || IsScalar(type)) { value(il, type, address); return; }
                var local = il.DeclareLocal(type.MakeByRefType());
                address();
                il.Emit(OpCodes.Stloc, local);
                foreach (var field in FieldsOf(type))
                    Visit(il, field.FieldType, () => { il.Emit(OpCodes.Ldloc, local); il.Emit(OpCodes.Ldflda, field); }, value);
            }

            static string Suffix(Type type) => type.IsValueType ? Type.GetTypeCode(type).ToString() : "Ref";

            static void WriteValue(ILGenerator il, Type type, Action address)
            {
                il.Emit(OpCodes.Ldarg_0);
                address();
                if (type.IsValueType) il.Emit(OpCodes.Ldobj, type); else il.Emit(OpCodes.Ldind_Ref);
                il.Emit(OpCodes.Call, typeof(Writer).GetMethod("Write" + Suffix(type)));
            }

            static void ReadValue(ILGenerator il, Type type, Action address)
            {
                address();
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Call, typeof(Reader).GetMethod("Read" + Suffix(type)));
                if (type.IsValueType) il.Emit(OpCodes.Stobj, type); else il.Emit(OpCodes.Stind_Ref);
            }
        }

        abstract class CollectionCodec
        {
            public abstract void Write(Writer writer, object collection);
            public abstract void Read(Reader reader, object collection);
        }

        sealed class MapCodec<K, V> : CollectionCodec
        {
            public override void Write(Writer writer, object collection)
            {
                var map = (IDictionary<K, V>)collection;
                var keys = new K[map.Count]; var values = new V[map.Count];
                map.Keys.CopyTo(keys, 0); map.Values.CopyTo(values, 0);
                writer.WriteRef(keys); writer.WriteRef(values);
            }
            public override void Read(Reader reader, object collection)
            {
                var map = (IDictionary<K, V>)collection;
                var keys = (K[])reader.ReadRef(); var values = (V[])reader.ReadRef();
                reader.Fill.Add(() => { for (int i = 0; i < keys.Length; i++) map.Add(keys[i], values[i]); });
            }
        }

        sealed class SetCodec<T> : CollectionCodec
        {
            public override void Write(Writer writer, object collection)
            {
                var set = (HashSet<T>)collection;
                var items = new T[set.Count];
                set.CopyTo(items);
                writer.WriteRef(items);
            }
            public override void Read(Reader reader, object collection)
            {
                var set = (HashSet<T>)collection;
                var items = (T[])reader.ReadRef();
                reader.Fill.Add(() => { foreach (var item in items) set.Add(item); });
            }
        }

        sealed class Buffer
        {
            public byte[] Data = new byte[1 << 16];
            public int Length;
            public ref byte Take(int bytes)
            {
                int at = Length;
                Length += bytes;
                if (Length > Data.Length) Array.Resize(ref Data, Math.Max(Length, Data.Length * 2));
                return ref Data[at];
            }
            public void Int(int value) => Unsafe.WriteUnaligned(ref Take(4), value);
            public void Text(string value)
            {
                int bytes = Encoding.UTF8.GetByteCount(value);
                Int(bytes);
                if (bytes == 0) return;
                Take(bytes);
                Encoding.UTF8.GetBytes(value, 0, value.Length, Data, Length - bytes);
            }
        }

        sealed class Writer
        {
            readonly Dictionary<object, int> ids = new Dictionary<object, int>(ReferenceEqualityComparer.Instance);
            readonly Dictionary<string, int> strings = new Dictionary<string, int>();
            readonly List<object> objects = new List<object>();
            readonly List<Codec> codecs = new List<Codec>();
            readonly Dictionary<Type, int> typeIds = new Dictionary<Type, int>();
            readonly List<Type> types = new List<Type>();
            readonly Buffer data = new Buffer(), delegates = new Buffer();

            public void WriteRef(object value) => data.Int(Id(value));
            public void WriteBoolean(bool value) => data.Take(1) = value ? (byte)1 : (byte)0;
            public void WriteByte(byte value) => data.Take(1) = value;
            public void WriteSByte(sbyte value) => data.Take(1) = (byte)value;
            public void WriteChar(char value) => Unsafe.WriteUnaligned(ref data.Take(2), value);
            public void WriteInt16(short value) => Unsafe.WriteUnaligned(ref data.Take(2), value);
            public void WriteUInt16(ushort value) => Unsafe.WriteUnaligned(ref data.Take(2), value);
            public void WriteInt32(int value) => Unsafe.WriteUnaligned(ref data.Take(4), value);
            public void WriteUInt32(uint value) => Unsafe.WriteUnaligned(ref data.Take(4), value);
            public void WriteInt64(long value) => Unsafe.WriteUnaligned(ref data.Take(8), value);
            public void WriteUInt64(ulong value) => Unsafe.WriteUnaligned(ref data.Take(8), value);
            public void WriteSingle(float value) => Unsafe.WriteUnaligned(ref data.Take(4), value);
            public void WriteDouble(double value) => Unsafe.WriteUnaligned(ref data.Take(8), value);

            int Id(object value)
            {
                if (value == null) return 0;
                int id;
                var text = value as string;
                if (text != null ? strings.TryGetValue(text, out id) : ids.TryGetValue(value, out id)) return id;
                objects.Add(value);
                codecs.Add(Codec.For(value.GetType()));
                id = objects.Count;
                if (text != null) strings[text] = id; else ids[value] = id;
                return id;
            }

            int TypeId(Type type)
            {
                if (typeIds.TryGetValue(type, out int id)) return id;
                typeIds[type] = id = types.Count;
                types.Add(type);
                return id;
            }

            public byte[] Run(object root)
            {
                Id(root);
                for (int i = 0; i < objects.Count; i++)
                {
                    var value = objects[i];
                    var codec = codecs[i];
                    switch (codec.Kind)
                    {
                        case Kind.Fields:
                            Call(codec.BeforeWrite, value);
                            codec.Write(this, value);
                            Call(codec.AfterWrite, value);
                            break;
                        case Kind.StructArray: codec.Write(this, value); break;
                        case Kind.Collection: codec.Collection.Write(this, value); break;
                        case Kind.Delegate: WriteDelegate((Delegate)value); break;
                        case Kind.RawArray:
                            var bytes = Bytes((Array)value);
                            bool empty = bytes.IndexOfAnyExcept((byte)0) < 0;
                            WriteBoolean(!empty);
                            if (!empty) bytes.CopyTo(MemoryMarshal.CreateSpan(ref data.Take(bytes.Length), bytes.Length));
                            break;
                        case Kind.RefArray:
                            var array = (Array)value;
                            if (array.Length == 0) break;
                            ref var first = ref Unsafe.As<byte, object>(ref MemoryMarshal.GetArrayDataReference(array));
                            for (int j = 0; j < array.Length; j++) WriteRef(Unsafe.Add(ref first, j));
                            break;
                    }
                }

                var table = new Buffer();
                table.Int(objects.Count);
                for (int i = 0; i < objects.Count; i++)
                {
                    table.Int(TypeId(codecs[i].Kind == Kind.TypeName ? typeof(Type) : codecs[i].Type));
                    if (codecs[i].Kind == Kind.String) table.Text((string)objects[i]);
                    else if (codecs[i].Kind == Kind.TypeName) table.Text(((Type)objects[i]).AssemblyQualifiedName);
                    else if (objects[i] is Array array)
                        for (int d = 0; d < array.Rank; d++) table.Int(array.GetLength(d));
                }

                // Naming a type's fields can add further types, so the loop's bound grows.
                var layouts = new Buffer();
                for (int i = 0; i < types.Count; i++)
                {
                    layouts.Text(types[i].AssemblyQualifiedName);
                    var fields = Codec.For(types[i]).Fields;
                    layouts.Int(fields.Length);
                    foreach (var field in fields)
                    {
                        layouts.Text(FieldName(field));
                        layouts.Int(TypeId(field.FieldType.IsValueType ? field.FieldType : typeof(object)));
                    }
                }

                var file = new Buffer();
                file.Int(Magic);
                file.Int(types.Count);
                var parts = new[] { layouts, table, delegates, data };
                foreach (var part in parts) file.Int(part.Length);
                var result = new byte[file.Length + parts.Sum(p => p.Length)];
                int at = 0;
                foreach (var part in parts.Prepend(file)) { Array.Copy(part.Data, 0, result, at, part.Length); at += part.Length; }
                return result;
            }

            void WriteDelegate(Delegate value)
            {
                var calls = value.GetInvocationList();
                delegates.Int(calls.Length);
                foreach (var call in calls)
                {
                    var method = call.Method;
                    delegates.Text(method.DeclaringType.AssemblyQualifiedName);
                    delegates.Text(method.Name);
                    delegates.Text(DelegateSurrogate.Sig(method));
                    delegates.Text(method.IsGenericMethod ? string.Join("|", method.GetGenericArguments().Select(a => a.AssemblyQualifiedName)) : "");
                    delegates.Int(method.MetadataToken);
                    delegates.Int(Id(call.Target));
                }
            }
        }

        sealed class Layout
        {
            public Type Type;
            public Codec Codec;
            public string[] Names;
            public int[] FieldTypes;
            public bool Current;
        }

        sealed class Reader
        {
            readonly byte[] data;
            int at;
            object[] objects;
            Layout[] layouts;
            public readonly List<Action> Fill = new List<Action>();

            public Reader(byte[] data) { this.data = data; }

            ref byte Take(int bytes)
            {
                int start = at;
                at += bytes;
                if (at > data.Length) throw new SerializationException("save file is cut short");
                return ref data[start];
            }
            public object ReadRef() { int id = ReadInt32(); return id == 0 ? null : objects[id - 1]; }
            public bool ReadBoolean() => Take(1) != 0;
            public byte ReadByte() => Take(1);
            public sbyte ReadSByte() => (sbyte)Take(1);
            public char ReadChar() => Unsafe.ReadUnaligned<char>(ref Take(2));
            public short ReadInt16() => Unsafe.ReadUnaligned<short>(ref Take(2));
            public ushort ReadUInt16() => Unsafe.ReadUnaligned<ushort>(ref Take(2));
            public int ReadInt32() => Unsafe.ReadUnaligned<int>(ref Take(4));
            public uint ReadUInt32() => Unsafe.ReadUnaligned<uint>(ref Take(4));
            public long ReadInt64() => Unsafe.ReadUnaligned<long>(ref Take(8));
            public ulong ReadUInt64() => Unsafe.ReadUnaligned<ulong>(ref Take(8));
            public float ReadSingle() => Unsafe.ReadUnaligned<float>(ref Take(4));
            public double ReadDouble() => Unsafe.ReadUnaligned<double>(ref Take(8));

            string Text()
            {
                int bytes = ReadInt32();
                if (bytes == 0) return "";
                Take(bytes);
                return Encoding.UTF8.GetString(data, at - bytes, bytes);
            }

            public object Run()
            {
                if (ReadInt32() != Magic) throw new SerializationException("not a save file");
                layouts = new Layout[ReadInt32()];
                int delegateAt = 0, dataAt = 0;
                int layoutBytes = ReadInt32(), tableBytes = ReadInt32(), delegateBytes = ReadInt32();
                ReadInt32();
                delegateAt = at + layoutBytes + tableBytes;
                dataAt = delegateAt + delegateBytes;

                for (int i = 0; i < layouts.Length; i++)
                {
                    var layout = layouts[i] = new Layout { Type = Type.GetType(Text(), true) };
                    layout.Codec = Codec.For(layout.Type);
                    int count = ReadInt32();
                    layout.Names = new string[count];
                    layout.FieldTypes = new int[count];
                    for (int f = 0; f < count; f++) { layout.Names[f] = Text(); layout.FieldTypes[f] = ReadInt32(); }
                }
                foreach (var layout in layouts) layout.Current = IsCurrent(layout);

                objects = new object[ReadInt32()];
                var owners = new Layout[objects.Length];
                for (int i = 0; i < objects.Length; i++)
                {
                    var layout = owners[i] = layouts[ReadInt32()];
                    var codec = layout.Codec;
                    switch (codec.Kind)
                    {
                        case Kind.String: objects[i] = Text(); break;
                        case Kind.TypeName: objects[i] = Type.GetType(Text(), true); break;
                        case Kind.Delegate: break;
                        case Kind.Collection:
                            objects[i] = RuntimeHelpers.GetUninitializedObject(codec.Type);
                            codec.Type.GetConstructor(Instance, null, Type.EmptyTypes, null).Invoke(objects[i], null);
                            break;
                        case Kind.Fields: objects[i] = RuntimeHelpers.GetUninitializedObject(codec.Type); break;
                        default:
                            int rank = codec.Type.GetArrayRank();
                            if (rank == 1) { objects[i] = Array.CreateInstance(codec.Element, ReadInt32()); break; }
                            var lengths = new int[rank];
                            for (int d = 0; d < rank; d++) lengths[d] = ReadInt32();
                            objects[i] = Array.CreateInstance(codec.Element, lengths);
                            break;
                    }
                }

                at = delegateAt;
                for (int i = 0; i < objects.Length; i++)
                    if (owners[i].Codec.Kind == Kind.Delegate) objects[i] = ReadDelegate(owners[i].Type);

                at = dataAt;
                for (int i = 0; i < objects.Length; i++)
                {
                    var layout = owners[i];
                    switch (layout.Codec.Kind)
                    {
                        case Kind.Fields:
                            if (layout.Current) layout.Codec.Read(this, objects[i]);
                            else ReadOldFields(layout, objects[i]);
                            break;
                        case Kind.StructArray:
                            if (layout.Current) { layout.Codec.Read(this, objects[i]); break; }
                            var items = (Array)objects[i];
                            for (int j = 0; j < items.Length; j++)
                            {
                                var item = RuntimeHelpers.GetUninitializedObject(layout.Codec.Element);
                                ReadOldFields(layout, item);
                                items.SetValue(item, j);
                            }
                            break;
                        case Kind.Collection: layout.Codec.Collection.Read(this, objects[i]); break;
                        case Kind.RawArray:
                            if (!ReadBoolean()) break;
                            var bytes = Bytes((Array)objects[i]);
                            Take(bytes.Length);
                            data.AsSpan(at - bytes.Length, bytes.Length).CopyTo(bytes);
                            break;
                        case Kind.RefArray:
                            var array = (Array)objects[i];
                            if (array.Length == 0) break;
                            ref var first = ref Unsafe.As<byte, object>(ref MemoryMarshal.GetArrayDataReference(array));
                            for (int j = 0; j < array.Length; j++) Unsafe.Add(ref first, j) = ReadRef();
                            break;
                    }
                }
                foreach (var fill in Fill) fill();
                for (int i = 0; i < objects.Length; i++) Call(owners[i].Codec.AfterRead, objects[i]);
                return objects[0];
            }

            bool IsCurrent(Layout layout)
            {
                var fields = layout.Codec.Fields;
                if (fields.Length != layout.Names.Length) return false;
                for (int i = 0; i < fields.Length; i++)
                {
                    if (FieldName(fields[i]) != layout.Names[i]) return false;
                    var stored = layouts[layout.FieldTypes[i]];
                    if (stored.Type != (fields[i].FieldType.IsValueType ? fields[i].FieldType : typeof(object))) return false;
                    if (stored.Names.Length > 0 && !IsCurrent(stored)) return false;
                }
                return true;
            }

            void ReadOldFields(Layout layout, object target)
            {
                if (Codec.IsScalar(layout.Type)) { layout.Codec.Read(this, target); return; }
                for (int i = 0; i < layout.Names.Length; i++)
                {
                    var stored = layouts[layout.FieldTypes[i]];
                    object value;
                    if (!stored.Type.IsValueType) value = ReadRef();
                    else { value = RuntimeHelpers.GetUninitializedObject(stored.Type); ReadOldFields(stored, value); }
                    var field = layout.Codec.Fields.FirstOrDefault(f => FieldName(f) == layout.Names[i]);
                    if (field != null && (value == null ? !field.FieldType.IsValueType : field.FieldType.IsInstanceOfType(value))) field.SetValue(target, value);
                }
            }

            Delegate ReadDelegate(Type type)
            {
                Delegate result = null;
                for (int n = ReadInt32(); n > 0; n--)
                {
                    var owner = Type.GetType(Text(), true);
                    string name = Text(), signature = Text(), generic = Text();
                    int token = ReadInt32();
                    var target = ReadRef();
                    var methods = owner.GetMethods(Instance | BindingFlags.Static | BindingFlags.DeclaredOnly).Where(m => m.Name == name).ToArray();
                    var method = methods.FirstOrDefault(m => m.MetadataToken == token) ?? methods.First(m => DelegateSurrogate.Sig(m) == signature);
                    if (generic != "") method = method.MakeGenericMethod(generic.Split('|').Select(a => Type.GetType(a, true)).ToArray());
                    result = Delegate.Combine(result, method.IsStatic ? Delegate.CreateDelegate(type, method) : Delegate.CreateDelegate(type, target, method));
                }
                return result;
            }
        }

        static string FieldName(FieldInfo field) => field.DeclaringType.Name + "+" + field.Name;

        static Span<byte> Bytes(Array array)
        {
            if (array.Length == 0) return default;
            return MemoryMarshal.CreateSpan(ref MemoryMarshal.GetArrayDataReference(array), System.Buffer.ByteLength(array));
        }

        static void Call(MethodInfo[] callbacks, object target)
        {
            if (callbacks == null) return;
            foreach (var callback in callbacks) callback.Invoke(target, new object[] { default(StreamingContext) });
        }

        public static byte[] Write(object root) => new Writer().Run(root);
        public static object Read(byte[] data) => new Reader(data).Run();
    }
}
