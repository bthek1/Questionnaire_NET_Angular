using System.Reflection;
using System.Reflection.Emit;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;

namespace FormBuilder.Tests;

// AuthApi and FormApi are two programs (issue #23). FormApi has no users, no passwords and no email
// addresses, so it must not even load the code that handles them. What both need is in
// FormBuilder.Common. The compiler already stops one project from using the types of another that
// it does not reference; these tests stop the reference.
public class BoundaryTests
{
    private static readonly Assembly Form = typeof(Program).Assembly;
    private static readonly Assembly Auth = typeof(AuthApi.AuthProgram).Assembly;
    private static readonly Assembly Common = typeof(AccessToken).Assembly;

    private static bool IsIdentity(string name) =>
        name.StartsWith("Microsoft.AspNetCore.Identity") || name.StartsWith("Microsoft.Extensions.Identity");

    [Fact]
    public void FormApi_references_neither_AuthApi_nor_Identity()
    {
        var used = Form.GetReferencedAssemblies().Select(a => a.Name!).ToList();

        Assert.Contains(Common.GetName().Name, used);
        Assert.DoesNotContain(Auth.GetName().Name, used);
        Assert.DoesNotContain(used, IsIdentity);
        // Also no package that only comes along: the deps file lists everything the program loads.
        Assert.DoesNotContain(Packages(Form), p => IsIdentity(p) || p.StartsWith(Auth.GetName().Name!));
    }

    [Fact]
    public void AuthApi_does_not_reference_FormApi()
    {
        Assert.DoesNotContain(Form.GetName().Name, Auth.GetReferencedAssemblies().Select(a => a.Name));
        Assert.DoesNotContain(Packages(Auth), p => p.StartsWith(Form.GetName().Name!));
    }

    [Fact]
    public void Common_references_neither_API()
    {
        var used = Common.GetReferencedAssemblies().Select(a => a.Name!).ToList();

        Assert.DoesNotContain(Form.GetName().Name, used);
        Assert.DoesNotContain(Auth.GetName().Name, used);
        Assert.DoesNotContain(used, IsIdentity);
    }

    // The package and project names in <assembly>.deps.json, which the build puts next to the tests.
    private static IEnumerable<string> Packages(Assembly assembly)
    {
        var name = assembly.GetName().Name!;
        var deps = JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, name + ".deps.json")))!;
        return deps["libraries"]!.AsObject().Select(l => l.Key.Split('/')[0]).Where(l => l != name);
    }
}

// Issue #24: every write of FormApi is a command. An endpoint dispatches it and never writes to a
// database itself. This reads the compiled IL of the Api namespace, lambdas, closures and async
// state machines included, and lists every call to a write method of EF Core.
public class EndpointWriteTests
{
    private static readonly Dictionary<short, OpCode> OpCodesByValue = typeof(OpCodes)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Select(f => (OpCode)f.GetValue(null)!).ToDictionary(o => o.Value);

    private static readonly string[] WritePrefixes =
        ["SaveChanges", "Add", "Update", "Remove", "Attach", "ExecuteDelete", "ExecuteUpdate", "ExecuteSql", "BeginTransaction"];

    // DbContext, DbSet<T>, DatabaseFacade and the extension classes that hold ExecuteDelete,
    // ExecuteUpdate and ExecuteSql.
    private static bool IsWrite(MethodBase m) =>
        m.DeclaringType is { } t
        && (t.Namespace?.StartsWith("Microsoft.EntityFrameworkCore") is true || typeof(DbContext).IsAssignableFrom(t))
        && WritePrefixes.Any(m.Name.StartsWith);

    public static IEnumerable<string> WritesIn(Assembly assembly, string ns) =>
        from type in assembly.GetTypes()
        where type.Namespace == ns
        from method in type.GetMethods(BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
            .Cast<MethodBase>()
            .Concat(type.GetConstructors(BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
        from called in Calls(method)
        where IsWrite(called)
        select $"{type.FullName}.{method.Name} calls {called.DeclaringType!.Name}.{called.Name}";

    // Steps through the IL one instruction at a time, so an operand is never read as an opcode.
    private static IEnumerable<MethodBase> Calls(MethodBase method)
    {
        var il = method.GetMethodBody()?.GetILAsByteArray();
        if (il is null) yield break;
        var typeArgs = method.DeclaringType is { IsGenericType: true } t ? t.GetGenericArguments() : null;
        var methodArgs = method.IsGenericMethod ? method.GetGenericArguments() : null;
        for (var i = 0; i < il.Length;)
        {
            var value = il[i] == 0xFE ? (short)(0xFE00 | il[i + 1]) : il[i];
            var op = OpCodesByValue[value];
            i += op.Size;
            if (op.OperandType == OperandType.InlineMethod)
            {
                MethodBase? called = null;
                try { called = method.Module.ResolveMethod(BitConverter.ToInt32(il, i), typeArgs, methodArgs); }
                catch (ArgumentException) { }
                if (called is not null) yield return called;
            }
            i += op.OperandType switch
            {
                OperandType.InlineNone => 0,
                OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
                OperandType.InlineVar => 2,
                OperandType.InlineI8 or OperandType.InlineR => 8,
                OperandType.InlineSwitch => 4 + 4 * BitConverter.ToInt32(il, i),
                _ => 4,
            };
        }
    }

    [Fact]
    public void No_endpoint_writes_to_a_database()
    {
        Assert.Empty(WritesIn(typeof(Program).Assembly, "FormBuilder.FormApi.Api"));
    }

    // The scan finds the writes where they are, so an empty list above means something.
    [Fact]
    public void The_scan_finds_the_writes_of_the_command_handlers()
    {
        var writes = WritesIn(typeof(Program).Assembly, "FormBuilder.FormApi.Commands.Forms").ToList();

        Assert.Contains(writes, w => w.Contains("CreateFormHandler") && w.EndsWith("calls DbContext.Add"));
        Assert.Contains(writes, w => w.Contains("SubmitFormHandler") && w.EndsWith("calls RelationalDatabaseFacadeExtensions.ExecuteSqlInterpolatedAsync"));
        Assert.Contains(writes, w => w.Contains("DeleteFormHandler") && w.EndsWith("calls EntityFrameworkQueryableExtensions.ExecuteDeleteAsync"));
    }
}
