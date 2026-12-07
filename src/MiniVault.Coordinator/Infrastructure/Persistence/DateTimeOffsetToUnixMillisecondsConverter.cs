using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace MiniVault.Coordinator.Infrastructure.Persistence;

/// <summary>Stores UTC timestamps as Unix milliseconds so SQLite can order and compare them.</summary>
public sealed class DateTimeOffsetToUnixMillisecondsConverter : ValueConverter<DateTimeOffset, long>
{
    public DateTimeOffsetToUnixMillisecondsConverter()
        : base(
            value => value.ToUnixTimeMilliseconds(),
            value => DateTimeOffset.FromUnixTimeMilliseconds(value))
    {
    }
}
