namespace FormBuilder.FormApi.Auth;

// An organisation. Its users share its form types and battery types, and through them
// every form, battery and answer.
public class Tenant : ITimestamped
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

// The broker may deliver a message twice. A row here means its email was sent.
public class ProcessedMessage
{
    public Guid MessageId { get; set; }
    public DateTime ProcessedAt { get; set; }
}
