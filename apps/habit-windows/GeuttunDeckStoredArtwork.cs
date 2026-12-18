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
            // A profile may repeatedly alternate several different images with
            // the same sample. Keep the lookup small and never hold a strong ref.
            int start = hash.ToHashCode() & (recent.Length - 1);
            int replace = -1;
            for (int n = 0; n < 4; n++)
            {
                int index = (start + n) & (recent.Length - 1);
                var entry = recent[index];
                if (entry == null || !entry.TryGetTarget(out var text))
                {
                    if (replace < 0) replace = index;
                    if (entry == null) break;
                }
                else if (reader.ValueTextEquals(text)) return text;
            }
            var value = reader.GetString();
            if (value != null)
            {
                ref var cell = ref recent[replace < 0 ? start : replace];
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
