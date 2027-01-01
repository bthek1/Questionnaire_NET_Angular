using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using FormBuilder.FormApi.Data;

namespace FormBuilder.Tests;

// /api/public/offline: every open public form, for phones without a connection (issue #32).
public class OfflineEndpointTests(PostgresFixture fx) : ApiTest(fx)
{
    private const string Manifest = "/api/public/offline";
    private static readonly DateTime Time = new(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
    private static readonly Guid Ours = PostgresFixture.TenantId;

    private async Task<Guid> OtherTenant(bool exists = true)
    {
        var tenant = new RegisteredTenant { Id = Guid.CreateVersion7(), ProvisionedAt = exists ? null : Time };
        await using (var db = Catalog())
        {
            db.Add(tenant);
            await db.SaveChangesAsync();
        }
        if (exists) await Fx.ProvisionAsync(tenant.Id);
        return tenant.Id;
    }

    private async Task<T> Add<T>(Guid tenant, T row) where T : class
    {
        await using var db = Db(tenant);
        db.Add(row);
        await db.SaveChangesAsync();
        return row;
    }

    private Task<FormType> Type(Guid tenant, string title = "Type", bool isPublic = true, string json = """{"pages":[]}""") =>
        Add(tenant, new FormType { Title = title, TenantId = tenant, IsPublic = isPublic, FormJson = json });

    private Task<Form> Form(Guid tenant, FormType type, string name = "", DateTime? submitted = null) =>
        Add(tenant, new Form { FormTypeId = type.Id, Name = name, SubmittedAt = submitted, AnswersJson = """{"a":"prior secret"}""" });

    private async Task Log(Guid tenant, Form form, int from, params string[] values)
    {
        foreach (var (value, i) in values.Select((v, i) => (v, i)))
            await Add(tenant, new CommandLogEntry
            {
                TenantId = tenant, At = Time, ClientAt = Time, Seq = from + i, Command = RespondentCommands.ChangeAnswer, Entity = "form", EntityId = form.Id,
                Action = CommandLogEntry.Recorded, VisitorId = Visitor, PayloadJson = new JsonObject { ["name"] = "q", ["value"] = value }.ToJsonString(),
            });
    }

    private static readonly Guid Visitor = Guid.NewGuid();

    private static object Ref(Guid tenant, Form form, int? after = null) => new { tenant, token = form.ShareToken, after };
    private static object Ref(FormType type) => new { tenant = type.TenantId, id = type.Id };

    private async Task<JsonNode> Content(object[] types, params object[] forms)
    {
        var body = await Body(await Anonymous.PostAsJsonAsync($"{Manifest}/content", new { types, forms }));
        return body!;
    }

    private static IEnumerable<Guid> Tokens(JsonNode? body, string list = "forms") => body![list]!.AsArray().Select(x => (Guid)x!["token"]!);

    [Fact]
    public async Task The_manifest_holds_every_open_public_form_and_nothing_else()
    {
        var other = await OtherTenant();
        var (type, hidden, unused) = (await Type(Ours, "Mood"), await Type(Ours, "Hidden", isPublic: false), await Type(Ours, "Unused"));
        var theirs = await Type(other, "Sleep");
        var first = await Form(Ours, type, "first");
        await Form(Ours, type, "done", Time);
        await Form(Ours, hidden, "private");
        var last = await Form(other, theirs, "last");
        await Log(other, last, 0, "one", "two");

        var response = await Anonymous.GetAsync(Manifest);
        var body = await Body(response);

        Assert.Equal([last.ShareToken, first.ShareToken], Tokens(body));
        var row = body!["forms"]![0]!;
        Assert.Equal((other, theirs.Id, "last", 1), ((Guid)row["tenantId"]!, (Guid)row["formTypeId"]!, (string)row["name"]!, (int)row["seq"]!));
        Assert.Null(body["forms"]![1]!["seq"]);
        Assert.Equal(new[] { type.Id, theirs.Id }.Order(), body["types"]!.AsArray().Select(x => (Guid)x!["id"]!));
        Assert.Empty(body["unreadTenants"]!.AsArray());
        // Not the answers, and not the tenant's name.
        Assert.DoesNotContain("secret", body.ToJsonString());
        Assert.Equal(["forms", "types", "unreadTenants"], body.AsObject().Select(x => x.Key).Order());
        Assert.DoesNotContain(unused.Id.ToString(), body.ToJsonString());
        // The owner gets the same: private forms are not for a phone that others may use.
        Assert.Equal(body.ToJsonString(), (await Body(await Client.GetAsync(Manifest)))!.ToJsonString());
    }

    [Fact]
    public async Task A_manifest_that_did_not_change_is_a_304_until_a_form_changes()
    {
        var type = await Type(Ours);
        var form = await Form(Ours, type);
        async Task<HttpResponseMessage> Get(EntityTagHeaderValue? tag)
        {
            var request = new HttpRequestMessage(HttpMethod.Get, Manifest);
            if (tag is not null) request.Headers.IfNoneMatch.Add(tag);
            return await Anonymous.SendAsync(request);
        }
        var tag = (await Get(null)).Headers.ETag!;

        var same = await Get(tag);
        Assert.Equal(HttpStatusCode.NotModified, same.StatusCode);
        Assert.Empty(await same.Content.ReadAsByteArrayAsync());
        // As a compressing proxy returns it.
        Assert.Equal(HttpStatusCode.NotModified, (await Get(new(tag.Tag, isWeak: true))).StatusCode);

        await Log(Ours, form, 0, "one");
        var changed = await Get(tag);
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        Assert.NotEqual(tag, changed.Headers.ETag);

        await Patch($"/api/form-types/{type.Id}", new { title = "New" });
        Assert.Equal(HttpStatusCode.OK, (await Get(changed.Headers.ETag)).StatusCode);
    }

    [Fact]
    public async Task A_tenant_whose_database_does_not_answer_is_named_so_its_forms_stay_on_the_phones()
    {
        var gone = await OtherTenant(exists: false);
        var type = await Type(Ours);
        var form = await Form(Ours, type);

        var manifest = await Body(await Anonymous.GetAsync(Manifest));
        Assert.Equal([form.ShareToken], Tokens(manifest));
        Assert.Equal([gone], manifest!["unreadTenants"]!.AsArray().Select(x => (Guid)x!));

        var content = await Content([new { tenant = gone, id = Guid.NewGuid() }], Ref(Ours, form));
        Assert.Equal([form.ShareToken], Tokens(content));
        Assert.Equal([gone], content["unreadTenants"]!.AsArray().Select(x => (Guid)x!));
        // Nobody asked for it, so nobody waits for it.
        Assert.Empty((await Content([], Ref(Ours, form)))["unreadTenants"]!.AsArray());
    }

    [Fact]
    public async Task Content_gives_what_the_two_requests_for_one_form_give()
    {
        var other = await OtherTenant();
        var type = await Type(other, json: """{"pages":[{"name":"p1"}]}""");
        var form = await Form(other, type);
        await Log(other, form, 0, "one", "two", "three");
        var byToken = $"/api/tenants/{other}/forms/by-token/{form.ShareToken}";

        var content = await Content([Ref(type)], Ref(other, form));

        var single = await Body(await Anonymous.GetAsync(byToken));
        var definition = Assert.Single(content["types"]!.AsArray())!;
        Assert.True(JsonEquals(definition["formJson"], single!["formType"]!["formJson"]!.ToJsonString()));
        Assert.Equal((DateTime)single["formType"]!["updatedAt"]!, (DateTime)definition["version"]!);
        var log = Assert.Single(content["forms"]!.AsArray())!;
        Assert.True(JsonEquals(log["commands"], (await Body(await Anonymous.GetAsync($"{byToken}/commands")))!.ToJsonString()));
        Assert.True((bool)log["complete"]!);
        Assert.DoesNotContain("secret", content.ToJsonString());
        Assert.DoesNotContain(Visitor.ToString(), content.ToJsonString());

        var rest = await Content([], Ref(other, form, 1));
        Assert.Equal([2], rest["forms"]![0]!["commands"]!.AsArray().Select(x => (int)x!["seq"]!));
        Assert.Empty((await Content([], Ref(other, form, 2)))["forms"]![0]!["commands"]!.AsArray());
    }

    [Fact]
    public async Task Content_leaves_out_what_a_visitor_may_not_open()
    {
        var other = await OtherTenant();
        var (type, hidden) = (await Type(Ours), await Type(Ours, isPublic: false));
        var (submitted, secret, open) = (await Form(Ours, type, submitted: Time), await Form(Ours, hidden), await Form(Ours, type));

        // The last one names the wrong tenant.
        var content = await Content([Ref(hidden), new { tenant = other, id = type.Id }],
            Ref(Ours, submitted), Ref(Ours, secret), new { tenant = Ours, token = Guid.NewGuid() }, Ref(other, open));

        foreach (var (_, list) in content.AsObject()) Assert.Empty(list!.AsArray());
    }

    [Fact]
    public async Task A_large_answer_comes_in_parts_with_the_small_forms_first()
    {
        var type = await Type(Ours);
        var (photos, small, medium) = (await Form(Ours, type), await Form(Ours, type), await Form(Ours, type));
        var photo = new string('x', 3 * 1024 * 1024);
        await Log(Ours, photos, 0, photo, photo, "after the photos");
        await Log(Ours, small, 0, "one");
        await Log(Ours, medium, 0, photo);

        var first = await Content([Ref(type)], Ref(Ours, photos), Ref(Ours, small), Ref(Ours, medium));
        Assert.Equal([small.ShareToken, medium.ShareToken], Tokens(first));
        Assert.Equal([photos.ShareToken], first["later"]!.AsArray().Select(x => (Guid)x!));

        // One log that no answer can hold: each request goes on from the last.
        var seqs = new List<int>();
        var requests = 0;
        for (var complete = false; !complete; requests++)
        {
            var log = (await Content([], Ref(Ours, photos, seqs.Count > 0 ? seqs[^1] : null)))["forms"]!.AsArray().Single()!;
            seqs.AddRange(log["commands"]!.AsArray().Select(x => (int)x!["seq"]!));
            complete = (bool)log["complete"]!;
        }
        Assert.Equal([0, 1, 2], seqs);
        Assert.Equal(2, requests);
    }

    [Fact]
    public async Task A_definition_that_does_not_fit_comes_later()
    {
        var large = $$"""{"title":"{{new string('x', 3 * 1024 * 1024)}}"}""";
        var (a, b) = (await Type(Ours, json: large), await Type(Ours, json: large));
        var content = await Content([Ref(a), Ref(b)]);
        Assert.Single(content["types"]!.AsArray());
        Assert.Single(content["later"]!.AsArray());
    }

    [Fact]
    public async Task Content_checks_the_request()
    {
        var many = Enumerable.Range(0, 101).Select(_ => (object)new { tenant = Ours, token = Guid.NewGuid() }).ToArray();
        await Errors(await Anonymous.PostAsJsonAsync($"{Manifest}/content", new { types = Array.Empty<object>(), forms = many }));
        await Errors(await Anonymous.PostAsJsonAsync($"{Manifest}/content", new { types = new[] { new { tenant = Ours } }, forms = Array.Empty<object>() }));
        await Errors(await Anonymous.PostAsJsonAsync($"{Manifest}/content", new { }));
    }
}
