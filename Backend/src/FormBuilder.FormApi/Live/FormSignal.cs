namespace FormBuilder.FormApi.Live;

// "Something changed in this form." Never holds answers: a browser that hears it loads the
// events, where the access rules are. A lost or repeated signal is therefore harmless.
// Seq is the latest stored one, or null when unknown: the browser then loads what is new.
public record FormSignal(Guid TenantId, Guid FormId, int? Seq, bool Submitted = false);

public interface IFormSignals
{
    // Call it after the commit: a browser that loads before then finds nothing.
    void Publish(FormSignal signal);
}
