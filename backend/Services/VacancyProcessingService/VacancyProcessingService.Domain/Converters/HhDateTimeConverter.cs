using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace VacancyProcessingService.Domain.Converters;

public class HhDateTimeConverter : JsonConverter<DateTimeOffset?>
{
    public override DateTimeOffset? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null)
            return null;

        var value = reader.GetString();

        if (string.IsNullOrWhiteSpace(value))
            return null;
        
        if (value.Length >= 5 &&
            (value[^5] == '+' || value[^5] == '-') &&
            value[^3] != ':')
        {
            value = value.Insert(value.Length - 2, ":");
        }

        return DateTimeOffset.Parse(
            value,
            CultureInfo.InvariantCulture);
    }

    public override void Write(Utf8JsonWriter writer, DateTimeOffset? value, JsonSerializerOptions options)
    {
        if (value.HasValue)
            writer.WriteStringValue(value.Value);
        else
            writer.WriteNullValue();
    }
}