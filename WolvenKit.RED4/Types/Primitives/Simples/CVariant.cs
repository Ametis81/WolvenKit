namespace WolvenKit.RED4.Types;

[RED("Variant")]
public class CVariant : IRedPrimitive, IEquatable<CVariant>
{
    public IRedType? Value { get; set; }

    /// <summary>
    /// The type of an empty Variant (no value, only its type: an AIArgumentMapping's defaultValue of type Bool in the
    /// .behavior files); with a value, its type is the value's.
    /// </summary>
    public string? EmptyTypeName { get; set; }

    public bool Equals(CVariant? other)
    {
        if (ReferenceEquals(null, other))
        {
            return false;
        }

        if (ReferenceEquals(this, other))
        {
            return true;
        }

        return Equals(Value, other.Value) && (Value != null || EmptyTypeName == other.EmptyTypeName);
    }

    public override bool Equals(object? obj)
    {
        if (ReferenceEquals(null, obj))
        {
            return false;
        }

        if (ReferenceEquals(this, obj))
        {
            return true;
        }

        if (obj.GetType() != this.GetType())
        {
            return false;
        }

        return Equals((CVariant)obj);
    }

    public override int GetHashCode() => Value != null ? Value.GetHashCode() : EmptyTypeName?.GetHashCode() ?? 0;
}