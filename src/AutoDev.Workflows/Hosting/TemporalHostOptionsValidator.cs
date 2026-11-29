using Microsoft.Extensions.Options;

namespace AutoDev.Workflows.Hosting;

/// <summary>Validates <see cref="TemporalHostOptions"/> on start; production also needs payload keys (spec Section 11.5).</summary>
public sealed class TemporalHostOptionsValidator(bool production) : IValidateOptions<TemporalHostOptions>
{
    /// <inheritdoc />
    public ValidateOptionsResult Validate(string? name, TemporalHostOptions options)
    {
        var failures = new List<string>();
        if (string.IsNullOrWhiteSpace(options.Host)) failures.Add($"{TemporalHostOptions.Section}:Host is not set");
        if (string.IsNullOrWhiteSpace(options.Namespace)) failures.Add($"{TemporalHostOptions.Section}:Namespace is not set");
        if (production)
        {
            if (string.IsNullOrWhiteSpace(options.PayloadKeyId) || !options.PayloadKeys.ContainsKey(options.PayloadKeyId))
                failures.Add($"{TemporalHostOptions.Section}:PayloadKeyId must name one of PayloadKeys");
            foreach ((string id, string value) in options.PayloadKeys)
            {
                if (!IsAes256(value)) failures.Add($"Payload key {id} is not 32 bytes of base64");
            }
        }
        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    private static bool IsAes256(string base64)
    {
        Span<byte> buffer = stackalloc byte[64];
        return Convert.TryFromBase64String(base64, buffer, out int written) && written == 32;
    }
}
