namespace AutoDev.Contracts.Catalog;

/// <summary>One activity as declared by its contract interface.</summary>
/// <param name="InputType">The single input record type.</param>
/// <param name="OutputType">The result type, or <see cref="void"/> for <c>Task</c>.</param>
public sealed record ActivityDescriptor(
    string Name,
    Type Interface,
    string MethodName,
    string TaskQueue,
    string OptionsName,
    string Idempotency,
    string ImplementedBy,
    Type InputType,
    Type OutputType);
