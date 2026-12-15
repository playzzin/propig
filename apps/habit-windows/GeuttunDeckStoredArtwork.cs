using System.Text.Json;
using System.Text.Json.Serialization;

namespace ProPig.Habits;

// Image is optional. An old file can have a malformed string or a non-string JSON value there.
// Keep the original value for edits to the rest of this layout. Only a valid image may leave it.
[JsonConverter(typeof(GeuttunDeckStoredArtwork.Converter))]
internal sealed record GeuttunDeckStoredArtwork(string? Text, string? OtherJson)
{
    internal static GeuttunDeckStoredArtwork? FromText(string? value) => value == null ? null : new(value, null);

    internal sealed class Converter : JsonConverter<GeuttunDeckStoredArtwork>
    {
        public override GeuttunDeckStoredArtwork? Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.String) return FromText(reader.GetString());
            using var document = JsonDocument.ParseValue(ref reader);
            return new(null, document.RootElement.GetRawText());
        }

        public override void Write(Utf8JsonWriter writer, GeuttunDeckStoredArtwork value, JsonSerializerOptions options)
        {
            if (value.OtherJson is {} original) writer.WriteRawValue(original);
            else writer.WriteStringValue(value.Text);
        }
    }
}
