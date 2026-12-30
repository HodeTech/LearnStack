using System.Text;
using System.Text.Json;
using LearnStack.Api.Customization;
using LearnStack.Infrastructure.Validation;
using LearnStack.Modules.Customization.Application.Contracts.CustomFields;
using LearnStack.Modules.Customization.Application.CustomFields;
using LearnStack.Modules.Identity.Application.Contracts.CustomFields;
using LearnStack.SharedKernel.DataProtection;
using Microsoft.AspNetCore.Http;
using Xunit;
namespace LearnStack.Tests.Unit.Api.Customization;

public sealed class CustomFieldHttpInputTests
{
    private const string Schema = "{\"$schema\":\"https://json-schema.org/draft/2020-12/schema\",\"type\":\"object\",\"properties\":{\"value\":{\"type\":\"number\",\"minimum\":1e-200,\"maximum\":1e-100}},\"required\":[\"value\"],\"additionalProperties\":false}";
    private static string Input => "{\"targetEntity\":\"Membership\",\"key\":\"contact-preference\",\"schemaVersion\":1,\"schema\":" + Schema + ",\"labels\":{\"en\":\"Answer\"},\"piiCategory\":\"None\",\"isRequired\":false,\"sort\":0,\"purposeKey\":null,\"notices\":null,\"formLabels\":null}";
    [Fact]
    public async Task Definition_wire_retains_numeric_lexemes_and_requires_explicit_classification()
    {
        using var parsed = await Read(Input);
        Assert.NotNull(parsed); Assert.True(CustomFieldHttpInput.TryDefinition(parsed.RootElement, out var input));
        Assert.Contains("1e-200", input!.JsonSchema, StringComparison.Ordinal);
        using var missing = await Read(Input.Replace(",\"piiCategory\":\"None\"", "", StringComparison.Ordinal));
        Assert.Null(missing);
        using var wrong = await Read(Input.Replace("\"None\"", "0", StringComparison.Ordinal));
        Assert.NotNull(wrong); Assert.False(CustomFieldHttpInput.TryDefinition(wrong.RootElement, out _));
    }
    [Theory]
    [InlineData("\"key\":\"different\",")]
    [InlineData("\"k\\u0065y\":\"different\",")]
    [InlineData("\"unexpected\":false,")]
    [InlineData("\"invalid\\uD800\":false,")]
    public async Task Unknown_duplicate_and_escaped_duplicate_names_never_become_input(string prefix)
    { using var parsed = await Read("{" + prefix + Input[1..]); Assert.Null(parsed); }
    [Theory]
    [InlineData("\\uD800")]
    [InlineData("\\u0000")]
    public async Task Invalid_decoded_text_is_a_closed_refusal(string text)
    {
        using var parsed = await Read(Input.Replace("Answer", text, StringComparison.Ordinal));
        Assert.Null(parsed);
    }
    [Fact]
    public async Task Parser_bounds_actual_bytes_and_refuses_malformed_utf8_before_interpretation()
    {
        using var oversized = await Read(Input + new string(' ', 4096)); Assert.Null(oversized);
        var http = Context([0x7b, 0x22, 0xc0, 0xaf, 0x22, 0x3a, 0x31, 0x7d]);
        using var invalid = await CustomFieldHttpInput.ReadAsync(http, false, CustomFieldHttpInput.DefinitionFields); Assert.Null(invalid);
    }
    [Fact]
    public void Stored_jsonb_exponent_expansion_is_normalized_before_wire_editor_budget()
    {
        var physical = Schema.Replace("1e-200", "0." + new string('0', 199) + "1", StringComparison.Ordinal);
        var d = new CustomFieldDefinitionDto(Guid.CreateVersion7(), "Membership", "answer", 1, "Active", 0, false, physical,
            new Dictionary<string, string> { { "en", "Answer" } }, PersonalDataCategory.None, false, 0, null, null, 32);
        var normalized = new CustomFieldFormProfile(new JsonSchemaNetValidator()).NormalizeStored(d.JsonSchema);
        Assert.True(normalized.IsSuccess);
        var projected = CustomFieldResponseProjection.Definition(d with { JsonSchema = normalized.Value });
        Assert.True(Encoding.UTF8.GetByteCount(projected.Schema.GetRawText()) <= 2048);
        Assert.Contains("E-200", projected.Schema.GetRawText(), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0d, projected.Schema.GetProperty("properties").GetProperty("value").GetProperty("minimum").GetDouble() - 1e-200);
    }
    [Theory]
    [InlineData(27, true)]
    [InlineData(28, true)]
    [InlineData(29, false)]
    public void Notice_maps_are_all_or_nothing_at_the_16_KiB_reserve(int longerKeys, bool included)
    {
        // Six maps, 227 locale keys, 72 bytes per two-letter key and one more per
        // three-letter key. 6 * 2 + 227 * 72 + 28 = 16,384 bytes including comma reserves.
        var revisions = Enumerable.Range(0, 6).Select(index =>
        {
            var notices = Enumerable.Range(0, index == 5 ? 27 : 40)
                .Select(i => $"{(char)('a' + i / 26)}{(char)('a' + i % 26)}" + (index == 0 && i < longerKeys ? "x" : ""))
                .ToDictionary(key => key, _ => "Notice", StringComparer.Ordinal);
            return new MembershipCustomFieldDto($"key-{index:D2}", Guid.CreateVersion7(), 1, "Missing", false, null,
                new(Schema, notices, PersonalDataCategory.Sensitive, 0, "purpose", notices, null, "Active"));
        }).ToArray();
        var projection = CustomFieldResponseProjection.Values(new(Guid.CreateVersion7(), 1, revisions));
        Assert.All(projection.Fields, field => Assert.Equal(included, field.Definition.NoticeHashes is not null));
    }

    [Fact]
    public void Derived_notice_maps_cannot_crowd_out_forty_admitted_revisions_or_change_consent_text()
    {
        const string BooleanSchema = """{"$schema":"https://json-schema.org/draft/2020-12/schema","type":"object","properties":{"value":{"type":"boolean"}},"required":["value"],"additionalProperties":false}""";
        var locales = "en tr de fr it uk es pt nl hy ka ko ja zh ar fa bg hr hu pl sv no da fi et el ro sk cs he hi bn lv lt id kk th cy ur vi".Split(' ');
        var labels = locales.ToDictionary(key => key, _ => "x", StringComparer.Ordinal);
        var notices = locales.ToDictionary(key => key, _ => new string('a', 70), StringComparer.Ordinal);
        notices["tr"] = "İzin — test";
        var authoring = new CustomFieldDefinitionInput("Membership", "key-01", 1, BooleanSchema, labels,
            PersonalDataCategory.Sensitive, false, 0, "purpose", notices);
        Assert.True(new CustomFieldFormProfile(new JsonSchemaNetValidator()).Admit(BooleanSchema).IsSuccess);
        Assert.True(CustomFieldFormProfile.FitsAuthoringInput(authoring));
        Assert.True(CustomFieldFormProfile.ValidLocalizedLabels(notices, "en", locales, 512));
        var revisions = Enumerable.Range(0, 40).Select(i => new MembershipCustomFieldDto(
            $"key-{i:D2}", Guid.CreateVersion7(), 1, i < 20 ? "Withheld" : "Missing", false, null,
            new(BooleanSchema, labels, PersonalDataCategory.Sensitive, 0, "purpose", notices, null,
                i < 20 ? "Deprecated" : "Active"))).ToArray();
        var full = CustomFieldResponseProjection.Values(new(Guid.CreateVersion7(), 1, revisions));
        var single = Assert.Single(CustomFieldResponseProjection.Values(new(Guid.CreateVersion7(), 1, [revisions[0]])).Fields);
        Assert.Equal("88ea17ae4ceb0bf2a70d1ff506203f4b0507f9a71291c2db0a7e196d9fc4a8a7", single.Definition.NoticeHashes!["tr"]);
        Assert.Equal(40, full.Fields.Count);
        Assert.All(full.Fields, field =>
        {
            Assert.Null(field.Definition.NoticeHashes);
            Assert.Equal(notices, field.Definition.Notices);
        });
        var expanded = full with
        {
            Fields = full.Fields.Select(field => field with
            { Definition = field.Definition with { NoticeHashes = single.Definition.NoticeHashes } }).ToArray()
        };
        Assert.True(JsonSerializer.SerializeToUtf8Bytes(expanded, JsonSerializerOptions.Web).Length > 256 * 1024);
        Assert.True(JsonSerializer.SerializeToUtf8Bytes(full, JsonSerializerOptions.Web).Length <= 256 * 1024);
    }

    private static async Task<JsonDocument?> Read(string input) => await CustomFieldHttpInput.ReadAsync(Context(Encoding.UTF8.GetBytes(input)), false, CustomFieldHttpInput.DefinitionFields);
    private static DefaultHttpContext Context(byte[] bytes)
    { var http = new DefaultHttpContext(); http.Request.ContentType = "application/json"; http.Request.Body = new MemoryStream(bytes); return http; }
}
