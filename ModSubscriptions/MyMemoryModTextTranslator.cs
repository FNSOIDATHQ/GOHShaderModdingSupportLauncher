using System.Text.Json;

namespace GOHShaderModdingSupportLauncher.ModSubscriptions;

internal sealed class MyMemoryModTextTranslator(HttpMessageHandler? handler = null) : ModBatchTextTranslator(handler)
{
    private const int MaxBytes = 500;
    public override string Provider => "mymemory-anonymous-v1";
    public override ModTranslationCapabilities Capabilities { get; } = new(MaxBytes, 1, MaxBytes, ModTranslationSettings.Languages, MaxBytes);

    protected override HttpRequestMessage CreateRequest(IReadOnlyList<string> texts, string language) =>
        new(HttpMethod.Get, "https://api.mymemory.translated.net/get?langpair=autodetect%7C" + language +
            "&q=" + Uri.EscapeDataString(texts[0]));

    protected override string[] ParseResponse(JsonElement root, IReadOnlyList<string> texts, string language)
    {
        if (root.ValueKind != JsonValueKind.Object)
            throw new ModTranslationException(ModTranslationError.InvalidResponse);
        if (root.TryGetProperty("quotaFinished", out var quota) && quota.ValueKind == JsonValueKind.True)
            throw new ModTranslationException(ModTranslationError.QuotaExceeded);
        if (!root.TryGetProperty("responseStatus", out var status) ||
            status.ValueKind is not (JsonValueKind.Number or JsonValueKind.String))
            throw new ModTranslationException(ModTranslationError.InvalidResponse);

        switch (status.ToString())
        {
            case "200": break;
            case "429": throw new ModTranslationException(ModTranslationError.RateLimited);
            case "403" when root.TryGetProperty("responseDetails", out var details) && details.ValueKind == JsonValueKind.String &&
                string.Equals(details.GetString(), "PLEASE SELECT TWO DISTINCT LANGUAGES", StringComparison.OrdinalIgnoreCase):
                // Auto-detection found that the text is already in the requested language.
                return [texts[0]];
            default: throw new ModTranslationException(ModTranslationError.Unavailable);
        }

        if (!root.TryGetProperty("responseData", out var data) || data.ValueKind != JsonValueKind.Object ||
            !data.TryGetProperty("translatedText", out var value) || value.ValueKind != JsonValueKind.String ||
            value.GetString() is not { Length: > 0 and <= 24000 } translation || string.IsNullOrWhiteSpace(translation))
            throw new ModTranslationException(ModTranslationError.InvalidResponse);
        return [translation];
    }
}
