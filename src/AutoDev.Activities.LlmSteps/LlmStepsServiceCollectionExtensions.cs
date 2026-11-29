using AutoDev.Activities.LlmSteps.Claude;
using AutoDev.Activities.LlmSteps.Config;
using AutoDev.Activities.LlmSteps.Steps;
using AutoDev.Contracts.Activities;
using AutoDev.Data;
using Anthropic;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Temporalio.Extensions.Hosting;

namespace AutoDev.Activities.LlmSteps;

/// <summary>DI and Temporal registration for the LLM steps and the shared Claude client (scaffold convention).</summary>
public static class LlmStepsServiceCollectionExtensions
{
    /// <summary>
    /// Registers the <c>autodev-config</c> source, the <see cref="ILlmClient"/> and <see cref="ILlmStepActivities"/>.
    /// Production requires the official SDK client behind <c>autodev-llm-gateway</c>; Local mode uses the scripted
    /// model unless <c>AutoDev:Llm:Client</c> is <c>Anthropic</c>. Expects <c>AddAutoDevData</c> and <c>AddAutoDevPolicy</c>.
    /// </summary>
    public static IServiceCollection AddAutoDevLlmSteps(this IServiceCollection services, IConfiguration config)
    {
        bool production = string.Equals(config["AutoDev:Mode"] ?? AutoDevModes.Local, AutoDevModes.Production, StringComparison.OrdinalIgnoreCase);
        services.AddOptions<LlmOptions>().Bind(config.GetSection(LlmOptions.Section))
            .Validate(o => System.IO.Directory.Exists(o.ConfigPath), "AutoDev:Llm:ConfigPath must name the autodev-config directory")
            .Validate(o => o.Client is "Anthropic" or "Scripted", "AutoDev:Llm:Client must be Anthropic or Scripted")
            .Validate(o => !production || (o.Client == "Anthropic" && o.GatewayUrl is not null), "Production calls Claude through autodev-llm-gateway (AutoDev:Llm:GatewayUrl)")
            .Validate(o => o.MaxRetries is >= 0 and <= 5, "AutoDev:Llm:MaxRetries must be 0 to 5")
            .ValidateOnStart();
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<IConfigBundleSource, FileConfigBundleSource>();
        services.TryAddSingleton<ILlmClient>(sp =>
        {
            LlmOptions options = sp.GetRequiredService<IOptions<LlmOptions>>().Value;
            return options.Client == "Anthropic"
                ? new AnthropicLlmClient(sp.GetService<IAnthropicClient>() ?? AnthropicLlmClient.CreateSdkClient(options))
                : new ScriptedLlmClient(options.LocalScriptPath);
        });
        services.TryAddSingleton<StepOutputProcessor>();
        services.TryAddScoped<ILlmStepActivities, LlmStepActivities>();
        return services;
    }

    /// <summary>Registers <see cref="ILlmStepActivities"/> on an <c>autodev.llm</c> worker.</summary>
    public static ITemporalWorkerServiceOptionsBuilder AddAutoDevLlmStepActivities(this ITemporalWorkerServiceOptionsBuilder builder) =>
        builder.ApplyTemporalActivities<ILlmStepActivities>();
}
