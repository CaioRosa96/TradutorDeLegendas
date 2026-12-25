using System.Text.Json.Serialization;

namespace Tdl.Adapters.Translation.Serialization;

public sealed record DeepLRequest(
    [property: JsonPropertyName("text")] string[] Text,
    [property: JsonPropertyName("target_lang")] string TargetLang,
    [property: JsonPropertyName("source_lang"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? SourceLang = null);

public sealed record DeepLTranslationItem([property: JsonPropertyName("text")] string? Text);
public sealed record DeepLResponse([property: JsonPropertyName("translations")] List<DeepLTranslationItem>? Translations);

public sealed record GeminiPart([property: JsonPropertyName("text")] string? Text);
public sealed record GeminiContent(
    [property: JsonPropertyName("parts")] List<GeminiPart> Parts,
    [property: JsonPropertyName("role"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Role = null);
public sealed record GeminiGenerationConfig([property: JsonPropertyName("temperature")] double Temperature);
public sealed record GeminiRequest(
    [property: JsonPropertyName("systemInstruction")] GeminiContent SystemInstruction,
    [property: JsonPropertyName("contents")] List<GeminiContent> Contents,
    [property: JsonPropertyName("generationConfig")] GeminiGenerationConfig GenerationConfig);
public sealed record GeminiCandidate([property: JsonPropertyName("content")] GeminiContent? Content);
public sealed record GeminiResponse([property: JsonPropertyName("candidates")] List<GeminiCandidate>? Candidates);

public sealed record OpenAiMessage(
    [property: JsonPropertyName("role")] string Role,
    [property: JsonPropertyName("content")] string Content);
public sealed record OpenAiRequest(
    [property: JsonPropertyName("model")] string Model,
    [property: JsonPropertyName("temperature")] double Temperature,
    [property: JsonPropertyName("messages")] List<OpenAiMessage> Messages);
public sealed record OpenAiChoice([property: JsonPropertyName("message")] OpenAiMessage? Message);
public sealed record OpenAiResponse([property: JsonPropertyName("choices")] List<OpenAiChoice>? Choices);

public sealed record AniListGraphQlRequest<TVars>(
    [property: JsonPropertyName("query")] string Query,
    [property: JsonPropertyName("variables")] TVars Variables);
public sealed record AniListSearchVariables([property: JsonPropertyName("search")] string Search);
public sealed record AniListIdVariables([property: JsonPropertyName("id")] int Id);
public sealed record AniListTitle(
    [property: JsonPropertyName("romaji")] string? Romaji,
    [property: JsonPropertyName("english")] string? English);
public sealed record AniListMediaSummary(
    [property: JsonPropertyName("id")] int Id,
    [property: JsonPropertyName("title")] AniListTitle? Title);
public sealed record AniListPage([property: JsonPropertyName("media")] List<AniListMediaSummary>? Media);
public sealed record AniListSearchData([property: JsonPropertyName("Page")] AniListPage? Page);
public sealed record AniListSearchResponse([property: JsonPropertyName("data")] AniListSearchData? Data);

public sealed record AniListCharacterName(
    [property: JsonPropertyName("first")] string? First,
    [property: JsonPropertyName("last")] string? Last,
    [property: JsonPropertyName("full")] string? Full);
public sealed record AniListCharacterNode([property: JsonPropertyName("name")] AniListCharacterName? Name);
public sealed record AniListCharacters([property: JsonPropertyName("nodes")] List<AniListCharacterNode>? Nodes);
public sealed record AniListMediaCharacters([property: JsonPropertyName("characters")] AniListCharacters? Characters);
public sealed record AniListCharactersData([property: JsonPropertyName("Media")] AniListMediaCharacters? Media);
public sealed record AniListCharactersResponse([property: JsonPropertyName("data")] AniListCharactersData? Data);

[JsonSerializable(typeof(DeepLRequest))]
[JsonSerializable(typeof(DeepLResponse))]
[JsonSerializable(typeof(GeminiRequest))]
[JsonSerializable(typeof(GeminiResponse))]
[JsonSerializable(typeof(OpenAiRequest))]
[JsonSerializable(typeof(OpenAiResponse))]
[JsonSerializable(typeof(AniListGraphQlRequest<AniListSearchVariables>))]
[JsonSerializable(typeof(AniListGraphQlRequest<AniListIdVariables>))]
[JsonSerializable(typeof(AniListSearchResponse))]
[JsonSerializable(typeof(AniListCharactersResponse))]
public sealed partial class TranslationJsonContext : JsonSerializerContext;
