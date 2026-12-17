using System.Reflection;
using System.Text.Json.Nodes;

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
