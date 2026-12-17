namespace FormBuilder.Common;

// The message "email this to every user of the tenant" (routing key Topology.NotifyKey). Whoever
// sends it knows no address, and whoever emails it needs to know nothing about forms.
// Text goes out by email, which is not behind a sign-in: never put answers in it.
// Messages wait in a queue while the code changes, so add fields but do not rename them.
public record TenantNotice(Guid TenantId, string Subject, string Text, string Link);
