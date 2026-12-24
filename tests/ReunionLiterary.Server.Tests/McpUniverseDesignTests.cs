using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Npgsql;
using ReunionLiterary.Core.Access;
using ReunionLiterary.Core.Structures;
using ReunionLiterary.Data.Services;
using ReunionLiterary.Server.Accounts;
using ReunionLiterary.Server.Agents;

namespace ReunionLiterary.Server.Tests;

// The universe design tools and prompt (W-14.12), through the same endpoint as the other tools.
public sealed partial class McpEndpointTests
{
    private static readonly string[] DesignTools =
        ["start_universe_design", "save_universe_design", "list_universe_designs", "get_universe_design"];

    private static Dictionary<string, object?> DesignArgs(string name = "Harbor Street") => new()
    {
        ["design"] = new Dictionary<string, object?>
        {
            ["name"] = name,
            ["views"] = new[] { new Dictionary<string, object?> { ["key"] = "books", ["name"] = "Books" } },
            ["itemTypes"] = new[]
            {
                new Dictionary<string, object?> { ["key"] = "case", ["name"] = "Case", ["plural"] = "Cases", ["view"] = "books" },
            },
        },
    };

    private static Dictionary<string, object?> ArgsFor(string tool, Guid id) => tool switch
    {
        "save_universe_design" => DesignArgs(),
        "get_universe_design" => new() { ["designId"] = id.ToString() },
        _ => [],
    };

    private Task<IReadOnlyList<StructureDesignInfo>> MyDesignsAsync() =>
        AsPersonAsync(sp => sp.GetRequiredService<StructureDesignService>().ListAsync());

    private static string GuideExample()
    {
        var guide = UniverseDesignPrompts.Guide;
        var start = guide.IndexOf("```json", StringComparison.Ordinal) + "```json".Length;
        return guide[start..guide.IndexOf("```", start, StringComparison.Ordinal)];
    }

    [Fact]
    public void The_guides_example_builds_cleanly_and_its_limits_are_the_codes_W_14_12()
    {
        var result = StructureJson.DeserializeBlueprint(GuideExample()).Build();

        Assert.True(result.IsValid, string.Join("; ", result.Issues.Select(i => i.Message)));
        Assert.Empty(result.Issues);
        var flat = UniverseDesignPrompts.Guide.ReplaceLineEndings(" ");
        Assert.Contains(
            $"At most {StructureBlueprint.MaxViews} views, {StructureBlueprint.MaxItemTypes} item types, {StructureBlueprint.MaxContains} contains rules, "
            + $"{StructureBlueprint.MaxLinkTypes} link types and {StructureBlueprint.MaxPairs} pairs", flat, StringComparison.Ordinal);
        Assert.Contains($"at most {StructureBlueprint.MaxNameLength} characters, the description at most {StructureBlueprint.MaxDescriptionLength}", flat,
            StringComparison.Ordinal);
        Assert.Contains($"at most {StructureDesignService.MaxUnused} designs", flat, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_start_tool_and_the_prompt_give_the_same_guide_and_built_in_templates_only_W_14_12()
    {
        await AsPersonAsync(sp => sp.GetRequiredService<TemplateService>().CreateAsync("Secret project", "Private", BuiltInTemplates.Blank.Structure));
        await using var client = await ConnectAsync(await NewTokenAsync());

        var start = await CallAsync(client, "start_universe_design", []);
        var prompt = await client.GetPromptAsync("design_universe");

        Assert.Equal(["design_universe"], (await client.ListPromptsAsync()).Select(p => p.Name));
        Assert.Equal(start.GetProperty("guide").GetString(), ((TextContentBlock)Assert.Single(prompt.Messages).Content).Text);
        Assert.Equal(
            BuiltInTemplates.All.Select(t => t.Name),
            start.GetProperty("templates").EnumerateArray().Select(t => t.GetProperty("name").GetString()!));
        // Each template, asked for by name, can be saved as it was given.
        foreach (var name in BuiltInTemplates.All.Select(t => t.Name))
        {
            var one = await CallAsync(client, "start_universe_design", new() { ["template"] = name });
            var template = one.GetProperty("templates").EnumerateArray().Single(t => t.GetProperty("name").GetString() == name);
            var saved = await CallAsync(client, "save_universe_design", new() { ["design"] = template.GetProperty("design") });
            Assert.True(saved.GetProperty("saved").GetBoolean(), saved.ToString());
        }
    }

    [Fact]
    public async Task A_design_is_saved_revised_read_back_and_belongs_to_the_tokens_user_W_14_12()
    {
        await using var client = await ConnectAsync(await NewTokenAsync());

        var saved = await CallAsync(client, "save_universe_design", DesignArgs());

        Assert.True(saved.GetProperty("saved").GetBoolean());
        var id = saved.GetProperty("designId").GetGuid();
        Assert.Equal(1, saved.GetProperty("version").GetInt32());
        Assert.Contains("Case", saved.GetProperty("outline").GetString(), StringComparison.Ordinal);
        Assert.Equal($"http://localhost/?design={id}", saved.GetProperty("link").GetString());
        Assert.Contains("Start from", saved.GetProperty("whereToFind").GetString(), StringComparison.Ordinal);
        var mine = Assert.Single(await MyDesignsAsync());
        Assert.Equal((id, "Harbor Street", "Test agent"), (mine.Id, mine.Name, mine.AgentName));

        var revise = DesignArgs("Harbor Street Two");
        revise["designId"] = id.ToString();
        revise["expectedVersion"] = 1;
        Assert.Equal(2, (await CallAsync(client, "save_universe_design", revise)).GetProperty("version").GetInt32());
        Assert.Contains("get_universe_design", await FailsAsync(client, "save_universe_design", revise), StringComparison.Ordinal);

        var read = await CallAsync(client, "get_universe_design", new() { ["designId"] = id.ToString() });
        Assert.Equal((2, "Harbor Street Two", false), (read.GetProperty("version").GetInt32(),
            read.GetProperty("design").GetProperty("name").GetString()!, read.GetProperty("used").GetBoolean()));
        // What it gives back can be sent again.
        var again = await CallAsync(client, "save_universe_design",
            new() { ["design"] = read.GetProperty("design"), ["designId"] = id.ToString(), ["expectedVersion"] = 2 });
        Assert.True(again.GetProperty("saved").GetBoolean(), again.ToString());

        var listed = await CallAsync(client, "list_universe_designs", []);
        Assert.Equal(id, listed.GetProperty("designs")[0].GetProperty("designId").GetGuid());
        Assert.False(listed.GetProperty("truncated").GetBoolean());
    }

    [Fact]
    public async Task A_used_design_cannot_be_replaced_and_the_message_says_to_save_a_new_one_W_14_12()
    {
        await using var client = await ConnectAsync(await NewTokenAsync());
        var id = (await CallAsync(client, "save_universe_design", DesignArgs())).GetProperty("designId").GetGuid();
        await AsPersonAsync(sp => sp.GetRequiredService<UniverseService>().CreateFromDesignAsync(id, 1, "Made"));

        var args = DesignArgs();
        args["designId"] = id.ToString();
        args["expectedVersion"] = 1;
        Assert.Contains("new design", await FailsAsync(client, "save_universe_design", args), StringComparison.Ordinal);
        Assert.True((await CallAsync(client, "list_universe_designs", [])).GetProperty("designs")[0].GetProperty("used").GetBoolean());
    }

    [Fact]
    public async Task An_invalid_design_reports_every_problem_and_stores_nothing_W_14_12()
    {
        await using var client = await ConnectAsync(await NewTokenAsync());

        var result = await CallAsync(client, "save_universe_design", new()
        {
            ["design"] = new Dictionary<string, object?>
            {
                ["views"] = new[] { new Dictionary<string, object?> { ["key"] = "Bad", ["name"] = "V", ["kind"] = "grid" } },
                ["itemTypes"] = new[] { new Dictionary<string, object?> { ["key"] = "a", ["name"] = "A", ["view"] = "nowhere" } },
            },
        });

        Assert.False(result.GetProperty("saved").GetBoolean());
        var problems = result.GetProperty("problems").EnumerateArray().Select(p => p.GetString()).ToList();
        Assert.True(problems.Count >= 4, string.Join("; ", problems));
        Assert.Empty(await MyDesignsAsync());
    }

    [Theory]
    [InlineData("""{}""", "Give the design")]
    [InlineData("""{"design": "{\"name\":\"x\"}"}""", "JSON object")]
    [InlineData("""{"design": []}""", "JSON object")]
    [InlineData("""{"design": {"name": "x", "systemKey": "universe"}}""", "expected format at $.systemKey")]
    [InlineData("""{"design": {"name": "x", "views": [{"name": 5}]}}""", "expected format at $.views[0].name")]
    [InlineData("""{"design": {"name": "x", "itemTypes": {}}}""", "expected format at $.itemTypes")]
    [InlineData("""{"design": {"name": "x"}, "designId": 5}""", "designId")]
    [InlineData("""{"design": {"name": "x"}, "designId": "nope"}""", "designId")]
    [InlineData("""{"design": {"name": "x"}, "expectedVersion": "1"}""", "expectedVersion")]
    public async Task Bad_arguments_get_a_clear_message_W_14_12(string arguments, string expected)
    {
        await using var client = await ConnectAsync(await NewTokenAsync());
        var args = JsonElement.Parse(arguments).EnumerateObject().ToDictionary(p => p.Name, p => (object?)p.Value);

        Assert.Contains(expected, await FailsAsync(client, "save_universe_design", args), StringComparison.Ordinal);
        Assert.Empty(await MyDesignsAsync());
    }

    [Fact]
    public async Task An_oversized_design_is_refused_and_the_save_tool_describes_its_input_W_14_12()
    {
        await using var client = await ConnectAsync(await NewTokenAsync());
        var huge = DesignArgs(new string('x', UniverseDesignTools.MaxDesignLength));
        Assert.Contains("too large", await FailsAsync(client, "save_universe_design", huge), StringComparison.Ordinal);
        Assert.Contains("UUID", await FailsAsync(client, "get_universe_design", new() { ["designId"] = "nope" }), StringComparison.Ordinal);

        var tool = (await client.ListToolsAsync()).Single(t => t.Name == "save_universe_design");
        var design = tool.JsonSchema.GetProperty("properties").GetProperty("design");
        Assert.True(design.GetProperty("properties").TryGetProperty("itemTypes", out _), tool.JsonSchema.ToString());
        Assert.Equal(["design"], tool.JsonSchema.GetProperty("required").EnumerateArray().Select(r => r.GetString()!));
    }

    [Fact]
    public async Task The_save_tools_schema_names_the_choices_and_what_must_be_given_W_14_12()
    {
        await using var client = await ConnectAsync(await NewTokenAsync());
        var tool = (await client.ListToolsAsync()).Single(t => t.Name == "save_universe_design");
        var design = tool.JsonSchema.GetProperty("properties").GetProperty("design");

        static JsonElement Entry(JsonElement schema, string list) => schema.GetProperty("properties").GetProperty(list).GetProperty("items");
        static string[] Required(JsonElement schema) => [.. schema.GetProperty("required").EnumerateArray().Select(r => r.GetString()!)];
        static string[] Choices<T>()
            where T : struct, Enum => [.. Enum.GetNames<T>().Select(JsonNamingPolicy.CamelCase.ConvertName)];

        foreach (var (list, field, choices) in new[]
        {
            ("views", "kind", Choices<ViewKind>()), ("contains", "show", Choices<ChildDisplay>()), ("contains", "order", Choices<ChildOrdering>()),
            ("itemTypes", "dates", Choices<NodeDateMode>()), ("itemTypes", "manuscriptRole", Choices<ManuscriptRole>()),
        })
        {
            var property = Entry(design, list).GetProperty("properties").GetProperty(field);
            Assert.Equal("string", property.GetProperty("type").GetString());
            Assert.Equal(choices, property.GetProperty("enum").EnumerateArray().Select(c => c.GetString()!));
            Assert.InRange(property.GetProperty("description").GetString()!.Length, 1, 200);
        }

        // What the schema calls required is what a design can't do without.
        var full = JsonNode.Parse(GuideExample())!.AsObject();
        Assert.Equal(["name"], Required(design));
        foreach (var (list, required) in new[]
        {
            ("views", new[] { "key", "name" }), ("itemTypes", ["key", "name", "plural"]), ("contains", ["parent", "child"]),
            ("linkTypes", ["key", "name", "forward"]),
        })
        {
            Assert.Equal(required, Required(Entry(design, list)));
            // Without its view the last type would have no place at all, and without directional the last link needs a reverse label:
            // those are rules between fields, not fields a design must give.
            foreach (var field in Entry(design, list).GetProperty("properties").EnumerateObject().Select(f => f.Name).Where(f => f is not ("view" or "directional")))
            {
                // The last link type reads the same both ways, so it needs no reverse label.
                var changed = full.DeepClone().AsObject();
                var entry = changed[list]!.AsArray()[^1]!.AsObject();
                if (!entry.Remove(field))
                {
                    continue;
                }

                var result = StructureJson.DeserializeBlueprint(changed.ToJsonString()).Build();
                Assert.True(result.IsValid != required.Contains(field), $"{list}.{field}: valid without it = {result.IsValid}");
            }
        }
    }

    [Fact]
    public async Task The_guide_and_the_errors_name_the_parameter_and_explain_every_choice_W_14_12()
    {
        var guide = UniverseDesignPrompts.Guide;
        Assert.Contains("`expectedVersion`", guide, StringComparison.Ordinal);
        Assert.All(Enum.GetNames<ChildDisplay>(), n => Assert.Contains($"`{JsonNamingPolicy.CamelCase.ConvertName(n)}`", guide, StringComparison.Ordinal));

        await using var client = await ConnectAsync(await NewTokenAsync());
        var saved = await CallAsync(client, "save_universe_design", DesignArgs("One"));
        var args = DesignArgs("Two");
        args["designId"] = saved.GetProperty("designId").GetString();
        Assert.Contains("expectedVersion", await FailsAsync(client, "save_universe_design", args), StringComparison.Ordinal);
    }

    // Written as raw JSON over HTTP, as an agent's text arrives: the .NET client refuses to send half a surrogate pair itself.
    [Theory]
    [InlineData("\\u0000")]
    [InlineData("\\ud800")]
    public async Task Text_that_cannot_be_stored_is_reported_to_the_agent_W_14_12(string escape)
    {
        using var http = App.GetTestServer().CreateClient();
        var body = """{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"save_universe_design","arguments":{"design":"""
            + $$"""{"name":"Bad","description":"a{{escape}}b","views":[{"key":"v","name":"V"}]}"""
            + "}}}";
        using var request = new HttpRequestMessage(HttpMethod.Post, AgentServiceCollectionExtensions.EndpointPath)
        {
            Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json"),
        };
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", await NewTokenAsync());
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.Accept.ParseAdd("text/event-stream");

        var answer = await (await http.SendAsync(request)).Content.ReadAsStringAsync();

        // Half a surrogate pair is refused by the protocol layer before the tool sees it, with its own error.
        Assert.Contains(escape.EndsWith("0000", StringComparison.Ordinal) ? "control character" : "\"error\"", answer, StringComparison.Ordinal);
        Assert.Empty(await MyDesignsAsync());
    }

    [Fact]
    public async Task The_list_is_capped_at_the_item_limit_and_says_so_W_14_8_W_14_12()
    {
        await using var client = await ConnectAsync(await NewTokenAsync());
        await CallAsync(client, "save_universe_design", DesignArgs("One"));
        await CallAsync(client, "save_universe_design", DesignArgs("Two"));
        await SetNumberAsync(ServerSettingKeys.AgentMaxItems, 1);

        var listed = await CallAsync(client, "list_universe_designs", []);

        Assert.Equal(1, listed.GetProperty("designs").GetArrayLength());
        Assert.True(listed.GetProperty("truncated").GetBoolean());
    }

    [Fact]
    public async Task With_the_switch_off_every_design_tool_and_the_prompt_are_refused_W_14_12()
    {
        await using var client = await ConnectAsync(await NewTokenAsync());
        var id = (await CallAsync(client, "save_universe_design", DesignArgs())).GetProperty("designId").GetGuid();
        await AsPersonAsync(async sp =>
        {
            await sp.GetRequiredService<ServerSettingsService>().SetBoolAsync(ServerSettingKeys.AllowAgentAccess, false);
            return 0;
        });

        foreach (var tool in DesignTools)
        {
            Assert.Contains("turned off", await FailsAsync(client, tool, ArgsFor(tool, id)), StringComparison.Ordinal);
        }

        await Assert.ThrowsAnyAsync<Exception>(async () => await client.GetPromptAsync("design_universe"));
        Assert.Single(await MyDesignsAsync());
    }

    [Fact]
    public async Task A_read_only_token_starts_lists_and_reads_but_cannot_save_W_14_12()
    {
        await using var writer = await ConnectAsync(await NewTokenAsync());
        var id = (await CallAsync(writer, "save_universe_design", DesignArgs())).GetProperty("designId").GetGuid();
        await using var reader = await ConnectAsync(await NewTokenAsync(UniverseRole.Viewer));

        await CallAsync(reader, "start_universe_design", []);
        Assert.Single((await CallAsync(reader, "list_universe_designs", [])).GetProperty("designs").EnumerateArray());
        await CallAsync(reader, "get_universe_design", new() { ["designId"] = id.ToString() });
        Assert.Contains("read-only", await FailsAsync(reader, "save_universe_design", DesignArgs()), StringComparison.Ordinal);
        Assert.Single(await MyDesignsAsync());
    }

    [Theory]
    [InlineData("revoked")]
    [InlineData("expired")]
    [InlineData("disabled")]
    public async Task A_dead_token_or_disabled_account_reaches_no_design_tool_W_14_2_W_14_12(string how)
    {
        var (token, info) = await AsPersonAsync(async sp =>
        {
            var created = await sp.GetRequiredService<AgentService>().CreateTokenAsync(
                "Test agent", UniverseRole.Editor, how == "expired" ? TimeSpan.FromSeconds(5) : TimeSpan.FromDays(1));
            return (created.Token, created.Info);
        });
        await using var client = await ConnectAsync(token);
        var id = (await CallAsync(client, "save_universe_design", DesignArgs())).GetProperty("designId").GetGuid();

        await AsPersonAsync(async sp =>
        {
            switch (how)
            {
                case "revoked":
                    await sp.GetRequiredService<AgentService>().RevokeTokenAsync(info.Id);
                    break;
                case "disabled":
                    var users = sp.GetRequiredService<UserManager<ReunionIdentityUser>>();
                    var account = (await users.FindByIdAsync(_ownerId.ToString()))!;
                    await users.SetLockoutEnabledAsync(account, true);
                    await users.SetLockoutEndDateAsync(account, DateTimeOffset.MaxValue);
                    break;
                default:
                    await Task.Delay(info.ExpiresAt - DateTime.UtcNow + TimeSpan.FromSeconds(1), TestContext.Current.CancellationToken);
                    break;
            }

            return 0;
        });

        foreach (var tool in DesignTools)
        {
            await Assert.ThrowsAnyAsync<Exception>(async () => await client.CallToolAsync(tool, ArgsFor(tool, id)));
        }

        await Assert.ThrowsAnyAsync<Exception>(() => ConnectAsync(token));
    }

    [Fact]
    public async Task No_tool_shows_that_a_design_has_a_share_code_and_none_takes_one_W_14_12()
    {
        await using var client = await ConnectAsync(await NewTokenAsync());
        var id = (await CallAsync(client, "save_universe_design", DesignArgs())).GetProperty("designId").GetGuid();
        var get = new Dictionary<string, object?> { ["designId"] = id.ToString() };
        async Task<string> SeenAsync() =>
            (await CallAsync(client, "list_universe_designs", [])).GetRawText() + (await CallAsync(client, "get_universe_design", get)).GetRawText();

        var before = await SeenAsync();
        var share = await AsPersonAsync(sp => sp.GetRequiredService<StructureDesignService>().CreateShareCodeAsync(id, 1));

        Assert.Equal(before, await SeenAsync());
        var tools = await client.ListToolsAsync();
        Assert.All(tools, t => Assert.DoesNotContain("share", t.Name + t.Description + t.JsonSchema.GetRawText(), StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(share.Code, UniverseDesignPrompts.Guide, StringComparison.Ordinal);
        Assert.DoesNotContain("rld_", before, StringComparison.Ordinal);

        // A revision by the agent ends the code, and its reply says nothing about it.
        var revise = DesignArgs("Revised");
        revise["designId"] = id.ToString();
        revise["expectedVersion"] = 1;
        var reply = (await CallAsync(client, "save_universe_design", revise)).GetRawText();
        Assert.DoesNotContain("share", reply, StringComparison.OrdinalIgnoreCase);
        Assert.Null(await AsPersonAsync(sp => sp.GetRequiredService<StructureDesignService>().GetShareExpiryAsync(id)));
    }
}
