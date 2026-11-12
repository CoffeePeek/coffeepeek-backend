namespace CoffeePeek.Account.Application.Features.Notifications;

public closed record class PushSendResult
{
    public sealed record Accepted : PushSendResult;
    public sealed record Unregistered : PushSendResult;
    public sealed record Rejected : PushSendResult;
    public sealed record Retry(TimeSpan After) : PushSendResult;

    public string Outcome => this switch
    {
        Accepted => "Accepted",
        Unregistered => "Unregistered",
        Rejected => "Rejected",
        Retry => "Retry",
    };
}
