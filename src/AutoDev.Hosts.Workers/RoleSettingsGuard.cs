namespace AutoDev.Hosts.Workers;

/// <summary>
/// Least privilege at start-up (spec Sections 3.1 and 3.2): every credential setting, and the route to
/// <c>autodev-llm-gateway</c>, belongs to the roles listed here. A process whose roles own none of them refuses to start
/// when the setting is present, so a deployment manifest that hands a pool someone else's key fails fast instead of
/// quietly widening that pool's access. The DI wiring is the first line: a role only registers its own libraries.
/// </summary>
public static class RoleSettingsGuard
{
    private static readonly string[] AgentRoles = [WorkerRoles.AgentsExplore.Name, WorkerRoles.AgentsImplement.Name];
    private static readonly string[] SandboxRoles = [WorkerRoles.Sandbox.Name, WorkerRoles.Verify.Name];

    /// <summary>The guarded configuration keys (with everything below them) and the roles allowed to hold them.</summary>
    public static IReadOnlyList<(string Key, string[] Roles)> Rules { get; } =
    [
        // The Writer App (spec Section 3.1: the only holder of the Writer key). repo-fetcher has its own AutoDev:Sandbox:GitHubApp.
        ("AutoDev:GitHubWriter", [WorkerRoles.GitHubWrite.Name]),
        // The Claude Admin API key (spec Section 3.1: autodev-finops is its only holder).
        ("AutoDev:FinOps", [WorkerRoles.FinOps.Name]),
        // Only the LLM steps and the agent runners reach the gateway (spec Section 3.1).
        ("AutoDev:Llm:GatewayUrl", [WorkerRoles.Llm.Name, .. AgentRoles]),
        // The sandboxd run-token key and the agent-runner client certificate (spec Sections 3.1 and 9.1).
        ("AutoDev:Agents:RunTokenKeyBase64", AgentRoles),
        ("AutoDev:Agents:ClientKeyPemPath", AgentRoles),
        // The controller's run-token key and repo-fetcher's contents:read App (spec Sections 3.1 and 3.4 D11).
        ("AutoDev:Sandbox:RunTokenKey", SandboxRoles),
        ("AutoDev:Sandbox:RunTokenKeyVaultUri", SandboxRoles),
        ("AutoDev:Sandbox:GitHubApp", SandboxRoles),
        ("AutoDev:Sandbox:ClientKeyPath", SandboxRoles),
        // Slack, Teams and Jira credentials, the read-only GitHub App and the lease-signal key (spec Section 3.1).
        ("AutoDev:Chat:SlackBotToken", [WorkerRoles.Integrations.Name]),
        ("AutoDev:Chat:SlackBotTokenSecret", [WorkerRoles.Integrations.Name]),
        ("AutoDev:Chat:TeamsBot", [WorkerRoles.Integrations.Name]),
        ("AutoDev:Jira:ApiToken", [WorkerRoles.Integrations.Name]),
        ("AutoDev:Jira:ApiTokenSecret", [WorkerRoles.Integrations.Name]),
        ("AutoDev:GitHubReader:App", [WorkerRoles.Integrations.Name]),
        ("AutoDev:Control:LeaseSigningKeyId", [WorkerRoles.Integrations.Name]),
    ];

    /// <summary>The Anthropic SDK's own credential variables: workers never hold a Claude inference key (spec Section 3.1).</summary>
    public static IReadOnlyList<string> ClaudeKeyVariables { get; } = ["ANTHROPIC_API_KEY", "ANTHROPIC_AUTH_TOKEN"];

    /// <summary>
    /// Throws when a guarded setting is present but none of <paramref name="roles"/> may hold it, or, in Production, when a
    /// Claude key variable is set. Messages name the keys, never their values.
    /// </summary>
    public static void Enforce(IConfiguration config, IReadOnlyList<WorkerRole> roles, bool production, Func<string, string?> environment)
    {
        var violations = Rules
            .Where(rule => config.GetSection(rule.Key).Exists() && !roles.Any(role => rule.Roles.Contains(role.Name)))
            .Select(rule => $"{rule.Key} (allowed for {string.Join(", ", rule.Roles)})")
            .ToList();
        if (production) violations.AddRange(ClaudeKeyVariables.Where(v => !string.IsNullOrEmpty(environment(v))).Select(v => $"{v} (autodev-llm-gateway only)"));
        if (violations.Count > 0)
            throw new InvalidOperationException($"Least privilege: roles {string.Join(", ", roles.Select(r => r.Name))} must not hold {string.Join("; ", violations)}");
    }
}
