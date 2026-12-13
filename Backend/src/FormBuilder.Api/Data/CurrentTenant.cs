namespace FormBuilder.Api.Data;

// The tenant whose data a request works on: from the URL on a public endpoint, from the
// session on an owner endpoint. It says where to look and grants no access (Ownership).
// Set once, so nothing can switch a request to another tenant halfway.
public sealed class CurrentTenant
{
    private Guid? _id;

    public Guid Id => _id ?? throw new InvalidOperationException("This request has no tenant.");

    public void Set(Guid id)
    {
        if (_id is not null) throw new InvalidOperationException("The tenant of this request is already set.");
        _id = id;
    }
}
