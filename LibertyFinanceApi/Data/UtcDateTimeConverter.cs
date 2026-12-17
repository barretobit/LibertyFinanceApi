using System.Text.Json;
using System.Text.Json.Serialization;

namespace LibertyFinanceApi.Data;

/// <summary>
/// Times in the database are UTC, but come back without that mark. JSON writes them with
/// a "Z", so the website does not read them as local time.
/// </summary>
public sealed class UtcDateTimeConverter : JsonConverter<DateTime>
{
    public override DateTime Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.GetDateTime();

    public override void Write(Utf8JsonWriter writer, DateTime value, JsonSerializerOptions options) =>
        writer.WriteStringValue(DateTime.SpecifyKind(value, DateTimeKind.Utc));
}
