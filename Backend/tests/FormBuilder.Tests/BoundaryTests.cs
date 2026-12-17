using System.Reflection;
using Mono.Cecil;

namespace FormBuilder.Tests;

// The auth side and the form side become two programs (issue #23), so neither may use the other.
// What both need is in FormBuilder.Common. Read from the compiled code, because a `using` that
// nothing needs breaks no rule, and a fully qualified name breaks it without one.
public class BoundaryTests
{
    private const string Auth = "FormBuilder.FormApi.Auth";

    // They start the program or hold its migrations, and know both sides until Phase 4.
    private static readonly string[] Both = ["Program", "FormBuilder.FormApi.Cli", "FormBuilder.FormApi.Data.CatalogDbContext", "FormBuilder.FormApi.Data.CatalogTenant"];

    private enum Side { Auth, Form, Common, Both, Outside }

    [Fact]
    public void The_auth_side_and_the_form_side_do_not_use_each_other()
    {
        using var assembly = AssemblyDefinition.ReadAssembly(Assembly.GetAssembly(typeof(Program))!.Location);
        var types = assembly.MainModule.GetTypes().ToList();
        Assert.Contains(types, t => SideOf(t) == Side.Auth);
        Assert.Contains(types, t => SideOf(t) == Side.Common);

        var broken = types
            .SelectMany(t => Used(t).Select(used => (From: t, To: used)))
            .Where(x => (SideOf(x.From), SideOf(x.To)) is
                (Side.Auth, Side.Form or Side.Both) or (Side.Form, Side.Auth) or (Side.Common, Side.Auth or Side.Form or Side.Both))
            .Select(x => $"{Outermost(x.From).FullName} uses {Outermost(x.To).FullName}")
            .Distinct().Order();

        Assert.Empty(broken);
    }

    private static TypeReference Outermost(TypeReference t) => t.DeclaringType is { } outer ? Outermost(outer) : t;

    private static Side SideOf(TypeReference type)
    {
        var t = Outermost(type);
        if (Both.Contains(t.FullName) || t.Namespace == "FormBuilder.FormApi.Data.CatalogMigrations") return Side.Both;
        if (t.Namespace == Auth || t.Namespace.StartsWith(Auth + ".")) return Side.Auth;
        if (t.Namespace == "FormBuilder.Common") return Side.Common;
        return t.Namespace.StartsWith("FormBuilder.FormApi") ? Side.Form : Side.Outside;
    }

    private static IEnumerable<TypeReference> Used(TypeDefinition t)
    {
        IEnumerable<TypeReference?> all =
        [
            t.BaseType,
            .. t.Interfaces.Select(i => i.InterfaceType),
            .. t.Fields.Select(f => f.FieldType),
            .. t.Methods.SelectMany(m => m.Parameters.Select(p => p.ParameterType).Append(m.ReturnType)),
            .. t.Methods.Where(m => m.HasBody).SelectMany(m => m.Body.Variables.Select(v => v.VariableType)
                .Concat(m.Body.Instructions.SelectMany(i => Named(i.Operand)))),
        ];
        return all.OfType<TypeReference>().SelectMany(Parts);
    }

    private static IEnumerable<TypeReference> Named(object? operand) => operand switch
    {
        TypeReference type => [type],
        GenericInstanceMethod method => [method.DeclaringType, method.ReturnType, .. method.GenericArguments],
        MethodReference method => [method.DeclaringType, method.ReturnType],
        FieldReference field => [field.DeclaringType, field.FieldType],
        _ => [],
    };

    // List<Form[]> uses List, Form[] and Form.
    private static IEnumerable<TypeReference> Parts(TypeReference t) => t switch
    {
        GenericInstanceType generic => [generic.ElementType, .. generic.GenericArguments.SelectMany(Parts)],
        TypeSpecification wrapped => Parts(wrapped.ElementType),
        _ => [t],
    };
}
