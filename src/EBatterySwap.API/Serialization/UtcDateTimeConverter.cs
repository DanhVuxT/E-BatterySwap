using System.Text.Json;
using System.Text.Json.Serialization;

namespace EBatterySwap.API.Serialization;

/// <summary>SQL datetime2 stores UTC without a DateTimeKind; keep that timezone in API responses.</summary>
public sealed class UtcDateTimeConverter : JsonConverter<DateTime>
{
    // Preserve the input kind so validators still reject device timestamps without UTC.
    public override DateTime Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.GetDateTime();

    public override void Write(Utf8JsonWriter writer, DateTime value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.Kind == DateTimeKind.Unspecified
            ? DateTime.SpecifyKind(value, DateTimeKind.Utc)
            : value.ToUniversalTime());
}
