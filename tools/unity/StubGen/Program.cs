// 產生與驗證 Unity stub。
//   generate <Assembly-CSharp.dll> <roots.txt> <輸出資料夾> <report.json>
//   verify   <遊戲 Assembly-CSharp.dll> <Unity 編譯出的 Assembly-CSharp.dll> <report.json> <verify.json>
// 只輸出型別、基底類別、列舉值與序列化欄位，不輸出任何方法。結束碼：0 OK / 1 驗證不符 / 44 無法產生。
using System.Text;
using System.Text.Json;
using Mono.Cecil;

return args.FirstOrDefault() switch
{
    "generate" when args.Length == 5 => new Generator(args[1], args[3]).Run(args[2], args[4]),
    "verify" when args.Length == 5 => Verifier.Run(args[1], args[2], args[3], args[4]),
    _ => Usage(),
};

static int Usage()
{
    Console.Error.WriteLine("usage: generate <dll> <roots> <out> <report> | verify <game dll> <stub dll> <report> <out>");
    return 44;
}

internal static class Serial
{
    public const string Marker = "// MK-STUB generated locally; do not commit";

    public static bool IsUnityAssembly(TypeReference t)
    {
        var scope = t.Scope.Name.Replace(".dll", "");
        return scope.StartsWith("UnityEngine", StringComparison.Ordinal);
    }

    public static bool IsPrimitive(TypeReference t) => t.IsPrimitive || t.FullName == "System.String";

    public static bool IsSerializedField(FieldDefinition f)
    {
        if (f.IsStatic || f.IsLiteral || f.IsInitOnly || f.IsNotSerialized) return false;
        return f.IsPublic || f.CustomAttributes.Any(a => a.AttributeType.Name == "SerializeField");
    }

    public static TypeReference Element(TypeReference t)
    {
        if (t is ArrayType a) return a.ElementType;
        if (t is GenericInstanceType g && g.ElementType.FullName == "System.Collections.Generic.List`1") return g.GenericArguments[0];
        return t;
    }

    public static string Signature(TypeReference t)
    {
        if (t is ArrayType a) return Signature(a.ElementType) + "[]";
        if (t is GenericInstanceType g) return $"{g.ElementType.FullName}<{string.Join(",", g.GenericArguments.Select(Signature))}>";
        return t.FullName.Replace('/', '+');
    }
}

internal sealed class Generator(string dll, string output)
{
    private readonly ModuleDefinition _game = ModuleDefinition.ReadModule(dll, new ReaderParameters { AssemblyResolver = Resolver(dll) });
    private readonly Dictionary<string, TypeDefinition> _types = new();
    private readonly Dictionary<string, List<FieldDefinition>> _fields = new();
    private readonly List<string> _skipped = new();

    private static DefaultAssemblyResolver Resolver(string dll)
    {
        var r = new DefaultAssemblyResolver();
        r.AddSearchDirectory(Path.GetDirectoryName(Path.GetFullPath(dll))!);
        return r;
    }

    public int Run(string roots, string report)
    {
        var names = File.ReadAllLines(roots).Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith('#')).ToList();
        foreach (var name in names)
        {
            var type = _game.GetType(name);
            if (type is null)
            {
                Console.Error.WriteLine($"[stub] root type not found: {name}");
                return 44;
            }
            Visit(type);
        }
        if (Directory.Exists(output)) Directory.Delete(output, true);
        foreach (var type in _types.Values.Where(t => !t.IsNested)) Write(type);
        File.WriteAllText(report, JsonSerializer.Serialize(new
        {
            roots = names,
            types = _types.Keys.OrderBy(k => k).ToList(),
            serializedFields = _fields.ToDictionary(p => p.Key.Replace('/', '+'), p => p.Value.Select(f => f.Name).ToList()),
            skipped = _skipped.Distinct().OrderBy(s => s).ToList(),
        }, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine($"[stub] OK: {_types.Count} types, {_fields.Values.Sum(f => f.Count)} serialized fields, {_skipped.Distinct().Count()} skipped");
        return 0;
    }

    private void Visit(TypeDefinition type)
    {
        if (type.HasGenericParameters)
        {
            _skipped.Add($"{type.FullName}: generic type");
            return;
        }
        if (!_types.TryAdd(type.FullName, type)) return;
        if (type.IsNested) Visit(type.DeclaringType);
        if (type.BaseType?.Scope == _game && type.BaseType is TypeDefinition or TypeReference && !type.BaseType!.IsGenericInstance)
            Visit(type.BaseType!.Resolve());
        var fields = new List<FieldDefinition>();
        _fields[type.FullName] = fields;
        if (type.IsEnum) return;
        foreach (var field in type.Fields.Where(Serial.IsSerializedField))
        {
            if (field.Name.Contains('<'))
            {
                _skipped.Add($"{type.FullName}.{field.Name}: compiler generated name");
            }
            else if (Keep(field.FieldType))
            {
                fields.Add(field);
            }
            else
            {
                _skipped.Add($"{type.FullName}.{field.Name}: {Serial.Signature(field.FieldType)}");
            }
        }
    }

    private bool Keep(TypeReference fieldType)
    {
        var element = Serial.Element(fieldType);
        if (element is ArrayType || element is GenericInstanceType || element.IsGenericParameter) return false;
        if (Serial.IsPrimitive(element) || Serial.IsUnityAssembly(element)) return true;
        if (element.Scope != _game) return false;
        var def = element.Resolve();
        if (def is null || def.HasGenericParameters) return false;
        var usable = def.IsEnum || def.IsSerializable || DerivesFromUnityObject(def);
        if (usable) Visit(def);
        return usable;
    }

    private static bool DerivesFromUnityObject(TypeDefinition type)
    {
        for (var t = type.BaseType; t is not null; t = t.Resolve()?.BaseType)
        {
            if (t.FullName == "UnityEngine.Object") return true;
        }
        return false;
    }

    private static string Csharp(TypeReference t)
    {
        if (t is ArrayType a) return Csharp(a.ElementType) + "[]";
        if (t is GenericInstanceType g) return $"global::System.Collections.Generic.List<{Csharp(g.GenericArguments[0])}>";
        return t.FullName switch
        {
            "System.Boolean" => "bool", "System.Byte" => "byte", "System.SByte" => "sbyte", "System.Int16" => "short",
            "System.UInt16" => "ushort", "System.Int32" => "int", "System.UInt32" => "uint", "System.Int64" => "long",
            "System.UInt64" => "ulong", "System.Single" => "float", "System.Double" => "double", "System.Char" => "char",
            "System.String" => "string",
            _ => "global::" + t.FullName.Replace('/', '.'),
        };
    }

    private static readonly HashSet<string> Keywords = new()
    {
        "abstract", "as", "base", "bool", "break", "byte", "case", "catch", "char", "checked", "class", "const", "continue",
        "decimal", "default", "delegate", "do", "double", "else", "enum", "event", "explicit", "extern", "false", "finally",
        "fixed", "float", "for", "foreach", "goto", "if", "implicit", "in", "int", "interface", "internal", "is", "lock",
        "long", "namespace", "new", "null", "object", "operator", "out", "override", "params", "private", "protected",
        "public", "readonly", "ref", "return", "sbyte", "sealed", "short", "sizeof", "stackalloc", "static", "string",
        "struct", "switch", "this", "throw", "true", "try", "typeof", "uint", "ulong", "unchecked", "unsafe", "ushort",
        "using", "virtual", "void", "volatile", "while",
    };

    private static string Id(string name) => Keywords.Contains(name) ? "@" + name : name;

    private void Write(TypeDefinition type)
    {
        var text = new StringBuilder(Serial.Marker + "\n");
        var depth = 0;
        if (type.Namespace.Length > 0)
        {
            text.Append($"namespace {type.Namespace}\n{{\n");
            depth = 1;
        }
        Emit(type, text, depth);
        if (depth == 1) text.Append("}\n");
        var folder = Path.Combine(output, type.Namespace.Replace('.', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, type.Name + ".cs"), text.ToString(), new UTF8Encoding(false));
    }

    // A generic base is not stubbed, but the class must still be a MonoBehaviour for Unity.
    private static TypeReference? NearestPlainBase(TypeDefinition type)
    {
        var current = type.BaseType;
        while (current is { IsGenericInstance: true }) current = current.Resolve()?.BaseType;
        return current;
    }

    private void Emit(TypeDefinition type, StringBuilder text, int depth)
    {
        var pad = new string(' ', depth * 4);
        if (type.IsEnum)
        {
            var underlying = Csharp(type.Fields.First(f => f.Name == "value__").FieldType);
            text.Append($"{pad}public enum {Id(type.Name)} : {underlying}\n{pad}{{\n");
            foreach (var f in type.Fields.Where(f => f.IsLiteral)) text.Append($"{pad}    {Id(f.Name)} = {Convert.ToString(f.Constant, System.Globalization.CultureInfo.InvariantCulture)},\n");
            text.Append($"{pad}}}\n");
            return;
        }
        if (type.IsSerializable) text.Append($"{pad}[global::System.Serializable]\n");
        var kind = type.IsValueType ? "struct" : "class";
        var modifier = type.IsAbstract && !type.IsValueType && !type.IsSealed ? "abstract " : "";
        var baseType = NearestPlainBase(type);
        var parent = type.IsValueType || baseType is null || baseType.FullName == "System.Object" ? "" : " : " + Csharp(baseType);
        text.Append($"{pad}public {modifier}{kind} {Id(type.Name)}{parent}\n{pad}{{\n");
        foreach (var field in _fields[type.FullName])
        {
            var attribute = field.IsPublic ? "" : "[global::UnityEngine.SerializeField] ";
            text.Append($"{pad}    {attribute}public {Csharp(field.FieldType)} {Id(field.Name)};\n");
        }
        foreach (var nested in _types.Values.Where(t => t.DeclaringType == type)) Emit(nested, text, depth + 1);
        text.Append($"{pad}}}\n");
    }
}

internal static class Verifier
{
    public static int Run(string gameDll, string stubDll, string reportPath, string outPath)
    {
        var resolver = new DefaultAssemblyResolver();
        resolver.AddSearchDirectory(Path.GetDirectoryName(Path.GetFullPath(gameDll))!);
        var parameters = new ReaderParameters { AssemblyResolver = resolver };
        using var game = ModuleDefinition.ReadModule(gameDll, parameters);
        using var stub = ModuleDefinition.ReadModule(stubDll, parameters);
        using var report = JsonDocument.Parse(File.ReadAllText(reportPath));

        var problems = new List<string>();
        if (stub.Assembly.Name.Name != game.Assembly.Name.Name) problems.Add($"assembly name {stub.Assembly.Name.Name}");
        var types = report.RootElement.GetProperty("types").EnumerateArray().Select(t => t.GetString()!).ToList();
        var fieldCount = 0;
        foreach (var name in types)
        {
            var g = game.GetType(name);
            var s = stub.GetType(name);
            if (g is null || s is null)
            {
                problems.Add($"{name}: missing in {(g is null ? "game" : "stub")}");
                continue;
            }
            if (g.Namespace != s.Namespace || g.Name != s.Name) problems.Add($"{name}: name differs");
            var gBase = g.BaseType?.FullName;
            if (!g.IsValueType && gBase is not null && !g.BaseType!.IsGenericInstance && gBase != s.BaseType?.FullName)
                problems.Add($"{name}: base {s.BaseType?.FullName}, game {gBase}");
            problems.AddRange(s.Methods.Where(m => !m.IsConstructor).Select(m => $"{name}: method {m.Name}"));
            if (s.Methods.Any(m => m.IsConstructor && m.HasBody && m.Body.Instructions.Count > 16)) problems.Add($"{name}: constructor has logic");
            foreach (var f in s.Fields.Where(Serial.IsSerializedField))
            {
                fieldCount++;
                var original = g.Fields.FirstOrDefault(x => x.Name == f.Name);
                if (original is null) problems.Add($"{name}.{f.Name}: not in game");
                else if (!Serial.IsSerializedField(original)) problems.Add($"{name}.{f.Name}: not serialized in game");
                else if (Serial.Signature(original.FieldType) != Serial.Signature(f.FieldType))
                    problems.Add($"{name}.{f.Name}: {Serial.Signature(f.FieldType)}, game {Serial.Signature(original.FieldType)}");
            }
        }
        File.WriteAllText(outPath, JsonSerializer.Serialize(new { assembly = stub.Assembly.Name.Name, types = types.Count, fields = fieldCount, problems }, new JsonSerializerOptions { WriteIndented = true }));
        foreach (var p in problems) Console.WriteLine("[stub] " + p);
        Console.WriteLine($"[stub] verified {types.Count} types, {fieldCount} fields, {problems.Count} problem(s)");
        return problems.Count == 0 ? 0 : 1;
    }
}
