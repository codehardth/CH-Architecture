using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace CH.Architecture;

/// <summary>Values turned into text by interpolation or concatenation.</summary>
public static class Formatting
{
    public const string Culture = "Culture-dependent formatting";

    /// <param name="Doubt">Why a person must look, or null.</param>
    /// <param name="ToStringCall">The method that will run, when it is known.</param>
    public readonly record struct Value(string? Doubt, IMethodSymbol? ToStringCall, bool Exact = false);

    public static IOperation Strip(IOperation op)
    {
        while (op is IConversionOperation { OperatorMethod: null, IsImplicit: true } c) op = c.Operand;
        return op;
    }

    public static IEnumerable<Value> Values(IOperation op) => op switch
    {
        IInterpolationOperation i => [Of(i.Expression, i.FormatString?.ConstantValue.Value as string, true)],
        IInterpolatedStringAppendOperation { AppendCall: IInvocationOperation { Arguments: { Length: > 0 } a, TargetMethod.Name: "AppendFormatted" } } =>
            [Of(a[0].Value, a.Select(x => x.Value).Where(v => v.Type?.SpecialType == SpecialType.System_String).Skip(
                Strip(a[0].Value).Type?.SpecialType == SpecialType.System_String ? 1 : 0).FirstOrDefault()?.ConstantValue.Value as string, true)],
        IBinaryOperation { OperatorKind: BinaryOperatorKind.Add, Type.SpecialType: SpecialType.System_String } b =>
            [Of(b.LeftOperand, null, false), Of(b.RightOperand, null, false)],
        ICompoundAssignmentOperation { OperatorKind: BinaryOperatorKind.Add, Type.SpecialType: SpecialType.System_String } a => [Of(a.Value, null, false)],
        _ => []
    };

    // A hidden "new ToString" does not participate in the object.ToString virtual slot.
    static bool ObjectSlot(IMethodSymbol method)
    {
        if (method.Parameters.Length != 0 || method.Arity != 0) return false;
        while (method.OverriddenMethod is { } parent) method = parent;
        return method.ContainingType.SpecialType == SpecialType.System_Object;
    }

    static Value Of(IOperation value, string? format, bool usesFormattable)
    {
        var type = Strip(value).Type;
        if (type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } n) type = n.TypeArguments[0];
        if (type is null || type.TypeKind == TypeKind.Enum || type.SpecialType is SpecialType.System_String or SpecialType.System_Char or SpecialType.System_Boolean)
            return default;
        var name = type.ToDisplayString();
        if (name == "System.Guid") return default;
        // Policy choice: a plain integer passes. Its negative sign does vary by culture (sv-SE uses U+2212), but
        // flagging every {count} would bury the findings that matter. Pin the culture where the text is parsed again.
        if (type.SpecialType is >= SpecialType.System_SByte and <= SpecialType.System_UInt64)
            return string.IsNullOrEmpty(format) || format[0] is 'D' or 'd' or 'X' or 'x' or 'B' or 'b' ? default : new(Culture, null);
        // Invariant culture cannot pin the local UTC offset.
        if (type.SpecialType == SpecialType.System_DateTime && format != null &&
            (format is "U" or "o" or "O" || format.AsSpan().ContainsAny('z', 'K')))
            return new("Format can depend on the time zone", null);
        if (type.SpecialType is SpecialType.System_Decimal or SpecialType.System_Double or SpecialType.System_Single or SpecialType.System_DateTime
            || name is "System.DateOnly" or "System.TimeOnly" or "System.DateTimeOffset")
            return new(Culture, null);
        if (type is not INamedTypeSymbol { TypeKind: TypeKind.Class or TypeKind.Struct } || type.SpecialType == SpecialType.System_Object ||
            usesFormattable && type.AllInterfaces.Any(i => i.ToDisplayString() == "System.IFormattable"))
            return new("Formatting decided at run time", null);
        for (ITypeSymbol? t = type; t != null; t = t.BaseType)
            if (t.GetMembers("ToString").OfType<IMethodSymbol>().FirstOrDefault(ObjectSlot) is { } method)
                // object and ValueType print the type name. A synthesized record ToString formats every member.
                return t.SpecialType is SpecialType.System_Object or SpecialType.System_ValueType && (type.IsSealed || type.IsValueType) ? default
                    : method.IsImplicitlyDeclared ? new("Formats every record member", null) : new(null, method, type.IsSealed);
        return new("Formatting decided at run time", null);
    }
}
