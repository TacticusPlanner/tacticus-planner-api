using FastEndpoints;
using Microsoft.Extensions.Primitives;

namespace TacticusPlanner.Api.Features.Analytics;

/// <summary>
/// Binds request values that only feed a <see cref="ProductEvent"/>. The default enum binding answers 400 for a value
/// it doesn't know, which would block the player's action over analytics, and accepts an undefined number, which would
/// reach PostHog as a free value. Here anything that isn't a declared value becomes <c>default</c> (<c>Unknown</c>).
/// </summary>
public static class ProductEventValueParser
{
    public static ParseResult Parse<TEnum>(StringValues input) where TEnum : struct, Enum =>
        new(true, Enum.TryParse<TEnum>(input.ToString(), ignoreCase: true, out var value) && Enum.IsDefined(value)
            ? value
            : default(TEnum));
}
