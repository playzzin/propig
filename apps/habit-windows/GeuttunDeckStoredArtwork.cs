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
        private readonly WeakReference<string>?[]? recent;

        public Converter() { }
        internal Converter(bool reuseText)
        {
            if (reuseText) recent = new WeakReference<string>?[512];
        }

        private string? ReadText(ref Utf8JsonReader reader)
        {
            // Parse the live file every time. A small sample only picks a candidate.
            // Never reuse an image unless the entire current JSON value matches.
            var raw = reader.ValueSpan;
            if (recent == null || reader.HasValueSequence || raw.Length is < 256 or > 256 * 1024)
                return reader.GetString();
            var hash = new HashCode();
            hash.Add(raw.Length);
            hash.AddBytes(raw.Slice(raw.Length / 2, 16));
            ref var cell = ref recent[hash.ToHashCode() & (recent.Length - 1)];
            if (cell != null && cell.TryGetTarget(out var text) && reader.ValueTextEquals(text))
                return text;
            var value = reader.GetString();
            if (value != null)
            {
                if (cell == null) cell = new(value);
                else cell.SetTarget(value);
            }
            return value;
        }

        public override GeuttunDeckStoredArtwork? Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.String) return FromText(ReadText(ref reader));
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
