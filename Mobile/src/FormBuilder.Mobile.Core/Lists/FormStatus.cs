namespace FormBuilder.Mobile.Core.Lists;

// The same rule as formStatus() in the web app: the API sets startedAt when the first event is
// stored, so a form with any history is in progress until it is submitted.
public enum FormStatus { Pending, InProgress, Submitted }

public static class FormStatuses
{
    public static FormStatus Of(DateTimeOffset? startedAt, DateTimeOffset? submittedAt) =>
        submittedAt is not null ? FormStatus.Submitted
        : startedAt is not null ? FormStatus.InProgress
        : FormStatus.Pending;

    public static string Label(this FormStatus status) => status switch
    {
        FormStatus.Pending => "Pending",
        FormStatus.InProgress => "In progress",
        _ => "Submitted",
    };

    // batteryStatus() in the web app: in progress once any form has history.
    public static FormStatus OfBattery(bool complete, IEnumerable<FormStatus> forms) =>
        complete ? FormStatus.Submitted
        : forms.Any(f => f != FormStatus.Pending) ? FormStatus.InProgress
        : FormStatus.Pending;

    public static string BatteryLabel(this FormStatus status) => status == FormStatus.Submitted ? "Complete" : status.Label();

    // The value of the API's status filter.
    public static string Query(this FormStatus status) => status switch
    {
        FormStatus.Pending => "pending",
        FormStatus.InProgress => "in_progress",
        _ => "submitted",
    };
}
