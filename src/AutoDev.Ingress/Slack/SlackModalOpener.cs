using AutoDev.Contracts.Gates;
using AutoDev.Edge.Security.Verification;
using SlackNet;
using SlackNet.Blocks;

namespace AutoDev.Ingress.Slack;

/// <summary>
/// Opens the Request changes comment modal synchronously (spec Section 8.5: <c>views.open</c> with the click's
/// <c>trigger_id</c> within 3 s). This is the only Slack API call ingress makes, so it holds the bot token for it.
/// </summary>
public interface ISlackModalOpener
{
    /// <summary>Opens the modal; its submission comes back to <c>/slack/interactivity</c> as the decision.</summary>
    Task OpenCommentModalAsync(string triggerId, ModalMetadata metadata, CancellationToken cancellationToken = default);
}

/// <summary>SlackNet implementation (pinned 0.20.1, behind this port per spec Section 11.2).</summary>
public sealed class SlackNetModalOpener(SlackOptions slack) : ISlackModalOpener
{
    private readonly ISlackApiClient _api = new SlackServiceBuilder()
        .UseApiToken(slack.BotToken ?? throw new InvalidOperationException("AutoDev:Slack:BotToken is required"))
        .GetApiClient();

    /// <inheritdoc />
    public Task OpenCommentModalAsync(string triggerId, ModalMetadata metadata, CancellationToken cancellationToken = default) =>
        _api.Views.Open(new ModalViewDefinition
        {
            Title = "Request changes",
            Submit = "Submit",
            Close = "Cancel",
            CallbackId = GateCardAction.SlackCommentCallbackId,
            PrivateMetadata = metadata.ToJson(),
            Blocks =
            {
                new InputBlock
                {
                    BlockId = "comment",
                    Label = "What should change in the plan?",
                    Element = new PlainTextInput { ActionId = "comment", Multiline = true, MaxLength = 2000 },
                },
            },
        }, triggerId: triggerId, cancellationToken: cancellationToken);
}

/// <summary>Local mode: records the request instead of calling Slack (there is no Slack workspace locally).</summary>
public sealed class LocalModalOpener : ISlackModalOpener
{
    private readonly List<ModalMetadata> _opened = [];

    /// <summary>The modals "opened" so far.</summary>
    public IReadOnlyList<ModalMetadata> Opened
    {
        get
        {
            lock (_opened) return _opened.ToList();
        }
    }

    /// <inheritdoc />
    public Task OpenCommentModalAsync(string triggerId, ModalMetadata metadata, CancellationToken cancellationToken = default)
    {
        lock (_opened) _opened.Add(metadata);
        return Task.CompletedTask;
    }
}
