#if !NET11_0_OR_GREATER
namespace System.Runtime.CompilerServices;

// The C# 15 compiler needs these two types. .NET 11 ships them and .NET 10 does not.
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, AllowMultiple = false)]
public sealed class UnionAttribute : Attribute;

public interface IUnion
{
    object? Value { get; }
}
#endif
