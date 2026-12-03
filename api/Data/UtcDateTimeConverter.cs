using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace api.Data;

// datetime2 does not record whether a time is UTC, so values read back would come out as "unspecified"
// and be sent without the "Z"; every DateTime in this app is UTC, so mark it as UTC when reading
public class UtcDateTimeConverter : ValueConverter<DateTime, DateTime>
{
    public UtcDateTimeConverter()
        : base(
            convertToProviderExpression: value => value,
            convertFromProviderExpression: value => DateTime.SpecifyKind(value, DateTimeKind.Utc))
    {
    }
}
